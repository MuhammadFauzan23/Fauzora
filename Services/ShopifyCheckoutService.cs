using System.Globalization;
using Fauzora.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fauzora.Services;

public sealed record ShopifyCheckoutLinkResult(bool Success, string? Url, string Message);

public sealed class ShopifyCheckoutService(
    AppDbContext db,
    IOptions<ShopifyOptions> options)
{
    public async Task<ShopifyCheckoutLinkResult> CreateCartUrlAsync(
        string customerId,
        IReadOnlyCollection<int> selectedCartItemIds,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        try
        {
            settings.Validate();
        }
        catch (InvalidOperationException ex)
        {
            return new(false, null, ex.Message);
        }

        var selectedIds = selectedCartItemIds.Distinct().ToArray();
        if (selectedIds.Length == 0)
            return new(false, null, "Pilih minimal satu barang untuk checkout.");

        var cart = await db.CartItems
            .Include(item => item.Product)
            .Where(item => item.UserId == customerId && selectedIds.Contains(item.Id))
            .ToListAsync(cancellationToken);

        if (cart.Count != selectedIds.Length)
            return new(false, null, "Pilihan barang tidak valid. Muat ulang keranjang dan coba lagi.");
        if (cart.Any(item => item.Product is null || !item.Product.IsActive ||
            item.Quantity <= 0 || item.Product.Stock < item.Quantity))
            return new(false, null, "Ada produk yang stoknya tidak mencukupi.");
        if (cart.Any(item => string.IsNullOrWhiteSpace(item.Product!.ShopifyVariantId)))
            return new(false, null, "Ada produk yang belum disinkronkan ke Shopify. Hubungi admin.");

        var lines = new List<string>(cart.Count);
        foreach (var item in cart)
        {
            var variantId = item.Product!.ShopifyVariantId!;
            var numericId = variantId[(variantId.LastIndexOf('/') + 1)..];
            if (!long.TryParse(numericId, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return new(false, null, $"ID varian Shopify produk {item.Product.Name} tidak valid.");

            lines.Add($"{numericId}:{item.Quantity}");
        }

        var cartPath = $"/cart/{string.Join(",", lines)}";
        var url = new UriBuilder(Uri.UriSchemeHttps, settings.ShopDomain) { Path = cartPath }.Uri.ToString();
        return new(true, url, "Checkout Shopify siap.");
    }
}
