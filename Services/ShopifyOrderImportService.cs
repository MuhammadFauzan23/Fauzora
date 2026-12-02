using System.Data;
using System.Globalization;
using System.Text.Json;
using Fauzora.Data;
using Fauzora.Models;
using Microsoft.EntityFrameworkCore;

namespace Fauzora.Services;

public sealed class ShopifyOrderImportService(
    AppDbContext db,
    ILogger<ShopifyOrderImportService> logger)
{
    private const decimal MaximumOrderAmount = 9999999999999999.99m;

    public async Task<bool> ImportPaidOrderAsync(
        string webhookId,
        string body,
        CancellationToken cancellationToken = default)
    {
        using var document = JsonDocument.Parse(body);
        var payload = document.RootElement;
        var orderId = ReadIdentifier(payload, "id");
        if (string.IsNullOrWhiteSpace(orderId))
            throw new ShopifyApiException("Webhook Shopify tidak memiliki ID pesanan.");
        if (!string.Equals(ReadString(payload, "financial_status"), "paid", StringComparison.OrdinalIgnoreCase))
            throw new ShopifyApiException("Webhook orders/paid tidak berisi status pembayaran paid.");
        if (!string.Equals(ReadString(payload, "currency"), "IDR", StringComparison.OrdinalIgnoreCase))
            throw new ShopifyApiException("Impor pesanan Shopify saat ini hanya mendukung mata uang IDR.");

        var lines = ReadLines(payload);
        if (lines.Count == 0)
            throw new ShopifyApiException("Pesanan Shopify tidak memiliki item yang dapat diimpor.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (await db.ShopifyWebhookReceipts.AnyAsync(receipt => receipt.WebhookId == webhookId, cancellationToken))
            return false;

        var existingOrder = await db.Orders.AnyAsync(order => order.ShopifyOrderId == orderId, cancellationToken);
        if (existingOrder)
        {
            db.ShopifyWebhookReceipts.Add(new ShopifyWebhookReceipt
            {
                WebhookId = webhookId,
                Topic = "orders/paid",
                ShopifyOrderId = orderId
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        var remoteProductIds = lines.Select(line => line.ProductId).Distinct().ToArray();
        var mappedProducts = await db.Products
            .Include(product => product.Seller)
            .Where(product => remoteProductIds.Contains(product.ShopifyProductId!))
            .ToListAsync(cancellationToken);
        var productByVariant = mappedProducts
            .Where(product => !string.IsNullOrWhiteSpace(product.ShopifyVariantId))
            .ToDictionary(product => product.ShopifyVariantId!, StringComparer.Ordinal);

        var resolvedLines = new List<(ShopifyOrderLine Line, Product Product)>(lines.Count);
        foreach (var line in lines)
        {
            if (!productByVariant.TryGetValue(line.VariantId, out var product) ||
                !string.Equals(product.ShopifyProductId, line.ProductId, StringComparison.Ordinal))
                throw new ShopifyApiException($"Produk Shopify {line.ProductId} / varian {line.VariantId} belum dipetakan ke Fauzora.");
            if (product.Seller is null)
                throw new ShopifyApiException($"Seller untuk produk Fauzora #{product.Id} tidak ditemukan.");
            resolvedLines.Add((line, product));
        }

        var shippingAddress = payload.TryGetProperty("shipping_address", out var address) &&
                              address.ValueKind == JsonValueKind.Object
            ? address
            : throw new ShopifyApiException("Pesanan Shopify tidak memiliki alamat pengiriman.");
        var customer = payload.TryGetProperty("customer", out var customerElement) &&
                       customerElement.ValueKind == JsonValueKind.Object
            ? customerElement
            : default;
        var buyerName = JoinName(
            ReadString(shippingAddress, "first_name"),
            ReadString(shippingAddress, "last_name"));
        if (string.IsNullOrWhiteSpace(buyerName))
            buyerName = JoinName(ReadString(customer, "first_name"), ReadString(customer, "last_name"));

        var email = ReadString(payload, "email") ?? ReadString(customer, "email");
        var phone = ReadString(shippingAddress, "phone") ??
                    ReadString(payload, "phone") ??
                    ReadString(customer, "phone");
        var checkoutGroupId = Guid.NewGuid();
        var orders = resolvedLines
            .GroupBy(item => item.Product.SellerId, StringComparer.Ordinal)
            .Select(group =>
            {
                var seller = group.First().Product.Seller!;
                var order = new Order
                {
                    CreatedAt = ReadDate(payload, "created_at")?.UtcDateTime ?? DateTime.UtcNow,
                    CustomerId = null,
                    ShopifyOrderId = orderId,
                    ShopifyBuyerName = Limit(buyerName, 100),
                    ShopifyBuyerEmail = Limit(email, 256),
                    ShopifyBuyerPhone = Limit(phone, 32),
                    SellerId = seller.Id,
                    SellerName = seller.FullName,
                    CheckoutGroupId = checkoutGroupId,
                    Status = OrderStatus.Processing,
                    CustomerAddressContactName = Limit(buyerName, 100),
                    CustomerAddressPhone = Limit(phone, 32),
                    CustomerAddressStreet = Limit(JoinAddress(
                        ReadString(shippingAddress, "address1"),
                        ReadString(shippingAddress, "address2")), 500),
                    CustomerAddressCity = Limit(ReadString(shippingAddress, "city"), 100),
                    CustomerAddressProvince = Limit(ReadString(shippingAddress, "province"), 100),
                    CustomerAddressPostalCode = Limit(ReadString(shippingAddress, "zip"), 20),
                    CustomerAddressCountry = Limit(ReadString(shippingAddress, "country"), 100),
                    SellerAddressContactName = seller.SellerAddressContactName,
                    SellerAddressPhone = seller.SellerAddressPhone,
                    SellerAddressStreet = seller.SellerAddressStreet,
                    SellerAddressVillage = seller.SellerAddressVillage,
                    SellerAddressDistrict = seller.SellerAddressDistrict,
                    SellerAddressCity = seller.SellerAddressCity,
                    SellerAddressProvince = seller.SellerAddressProvince,
                    SellerAddressPostalCode = seller.SellerAddressPostalCode,
                    SellerAddressDeliveryNote = seller.SellerAddressDeliveryNote
                };

                foreach (var item in group)
                {
                    var lineTotal = item.Line.UnitPrice * item.Line.Quantity - item.Line.DiscountTotal;
                    if (lineTotal > MaximumOrderAmount - order.Total)
                        throw new ShopifyApiException("Total sub-pesanan Shopify melebihi batas nilai yang dapat disimpan.");

                    order.Items.Add(new OrderItem
                    {
                        ProductId = item.Product.Id,
                        ProductName = item.Line.Name,
                        Quantity = item.Line.Quantity,
                        UnitPrice = item.Line.UnitPrice,
                        DiscountTotal = item.Line.DiscountTotal
                    });
                    order.Total += lineTotal;
                }

                return order;
            })
            .ToList();

        foreach (var productGroup in resolvedLines.GroupBy(item => item.Product.Id))
        {
            var quantity = productGroup.Sum(item => item.Line.Quantity);
            var affected = await db.Products
                .Where(product => product.Id == productGroup.Key && product.IsActive && product.Stock >= quantity)
                .ExecuteUpdateAsync(update => update.SetProperty(product => product.Stock, product => product.Stock - quantity),
                    cancellationToken);
            if (affected != 1)
                throw new ShopifyApiException($"Stok Fauzora tidak mencukupi untuk produk #{productGroup.Key}; pesanan belum diimpor.");
        }

        db.Orders.AddRange(orders);
        db.ShopifyWebhookReceipts.Add(new ShopifyWebhookReceipt
        {
            WebhookId = webhookId,
            Topic = "orders/paid",
            ShopifyOrderId = orderId
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Imported Shopify order {ShopifyOrderId} into {SellerOrderCount} seller orders",
                orderId, orders.Count);
            return true;
        }
        catch (DbUpdateException ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            if (await db.Orders.AnyAsync(order => order.ShopifyOrderId == orderId, cancellationToken))
                return false;

            logger.LogError(ex, "Database failed while importing Shopify order {ShopifyOrderId}", orderId);
            throw;
        }
    }

    private static List<ShopifyOrderLine> ReadLines(JsonElement payload)
    {
        if (!payload.TryGetProperty("line_items", out var items) || items.ValueKind != JsonValueKind.Array)
            throw new ShopifyApiException("Webhook Shopify tidak memiliki daftar line_items.");

        var lines = new List<ShopifyOrderLine>();
        foreach (var item in items.EnumerateArray())
        {
            var productId = ReadIdentifier(item, "product_id");
            var variantId = ReadIdentifier(item, "variant_id");
            var quantity = ReadInt(item, "quantity");
            var unitPrice = ReadDecimal(item, "price");
            if (string.IsNullOrWhiteSpace(productId) || string.IsNullOrWhiteSpace(variantId) ||
                quantity <= 0 || unitPrice < 0 || unitPrice > MaximumOrderAmount / quantity)
                throw new ShopifyApiException("Item pesanan Shopify memiliki product/variant/quantity/price yang tidak valid.");

            var discountTotal = 0m;
            if (item.TryGetProperty("discount_allocations", out var allocations) &&
                allocations.ValueKind == JsonValueKind.Array)
            {
                foreach (var allocation in allocations.EnumerateArray())
                {
                    var amount = ReadDecimal(allocation, "amount");
                    if (amount < 0 || amount > MaximumOrderAmount - discountTotal)
                        throw new ShopifyApiException("Diskon item Shopify tidak valid.");
                    discountTotal += amount;
                }
            }

            var lineGross = unitPrice * quantity;
            if (discountTotal < 0 || discountTotal > lineGross)
                throw new ShopifyApiException("Diskon item Shopify tidak valid.");

            lines.Add(new ShopifyOrderLine(
                productId,
                variantId,
                ReadString(item, "name") ?? "Produk Shopify",
                quantity,
                unitPrice,
                discountTotal));
        }

        return lines;
    }

    private static string? ReadIdentifier(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String => value.GetString(),
            _ => null
        };
    }

    private static int ReadInt(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var result) ? result : 0;

    private static DateTimeOffset? ReadDate(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var result)
            ? result
            : null;

    private static decimal ReadDecimal(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
            throw new ShopifyApiException($"Webhook Shopify tidak memiliki nilai {propertyName} yang diperlukan.");
        if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            throw new ShopifyApiException($"Nilai {propertyName} pada webhook Shopify tidak valid.");
        var raw = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var result))
            throw new ShopifyApiException($"Nilai {propertyName} pada webhook Shopify tidak valid.");
        return result;
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? JoinName(string? first, string? last) =>
        string.Join(" ", new[] { first, last }.Where(value => !string.IsNullOrWhiteSpace(value))).Trim() is { Length: > 0 } name
            ? name
            : null;

    private static string? JoinAddress(string? first, string? second) =>
        string.Join(", ", new[] { first, second }.Where(value => !string.IsNullOrWhiteSpace(value))).Trim() is { Length: > 0 } address
            ? address
            : null;

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= maxLength ? value : value[..maxLength];

    private sealed record ShopifyOrderLine(
        string ProductId,
        string VariantId,
        string Name,
        int Quantity,
        decimal UnitPrice,
        decimal DiscountTotal);
}
