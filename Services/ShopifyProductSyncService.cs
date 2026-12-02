using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Fauzora.Models;
using Fauzora.Repositories;
using Microsoft.Extensions.Options;

namespace Fauzora.Services;

public sealed class ShopifyProductSyncService(
    ShopifyGraphQlClient shopify,
    ProductRepository products,
    IOptions<ShopifyOptions> options,
    ILogger<ShopifyProductSyncService> logger)
{
    private const string ProductSetMutation = """
        mutation SyncFauzoraProduct($input: ProductSetInput!, $identifier: ProductSetIdentifiers, $synchronous: Boolean!) {
          productSet(input: $input, identifier: $identifier, synchronous: $synchronous) {
            product {
              id
              handle
              variants(first: 1) { nodes { id } }
            }
            userErrors { field message }
          }
        }
        """;

    private const string PublicationsQuery = """
        query FauzoraOnlineStorePublication {
          publications(first: 50) { nodes { id name } }
        }
        """;

    private const string PublishMutation = """
        mutation PublishFauzoraProduct($id: ID!, $publicationId: ID!) {
          publishablePublish(id: $id, input: { publicationId: $publicationId }) {
            userErrors { field message }
          }
        }
        """;

    private string? onlineStorePublicationId;

    public bool IsEnabled => options.Value.Enabled;

    public async Task<ServiceResult> SyncAsync(Product product, CancellationToken cancellationToken = default)
    {
        try
        {
            options.Value.Validate();
            var input = new
            {
                title = product.Name,
                descriptionHtml = product.Description,
                vendor = product.Seller?.FullName ?? "Fauzora",
                productType = product.Category?.Name ?? "",
                status = product.IsActive ? "ACTIVE" : "DRAFT",
                productOptions = new[]
                {
                    new { name = "Title", position = 1, values = new[] { new { name = "Default Title" } } }
                },
                variants = new[]
                {
                    new
                    {
                        id = ToGlobalId("ProductVariant", product.ShopifyVariantId),
                        optionValues = new[] { new { optionName = "Title", name = "Default Title" } },
                        price = product.Price.ToString("0.00", CultureInfo.InvariantCulture),
                        inventoryPolicy = "DENY",
                        inventoryItem = new { sku = $"FAU-{product.Id}", tracked = true, requiresShipping = true },
                        inventoryQuantities = new[]
                        {
                            new { locationId = options.Value.LocationId, name = "available", quantity = product.Stock }
                        }
                    }
                }
            };
            var variables = new
            {
                input,
                identifier = product.ShopifyProductId is null
                    ? null
                    : new { id = ToGlobalId("Product", product.ShopifyProductId) },
                synchronous = true
            };
            var data = await shopify.ExecuteAsync(ProductSetMutation, variables, cancellationToken);
            var payload = data.GetProperty("productSet");
            ThrowOnUserErrors(payload);
            var remoteProduct = payload.GetProperty("product");
            var productId = ToLegacyId(remoteProduct.GetProperty("id").GetString());
            var variant = remoteProduct.GetProperty("variants").GetProperty("nodes").EnumerateArray().FirstOrDefault();
            if (string.IsNullOrWhiteSpace(productId) || variant.ValueKind != JsonValueKind.Object)
                throw new ShopifyApiException("Shopify did not return a product and variant ID.");

            var variantId = ToLegacyId(variant.GetProperty("id").GetString());
            if (string.IsNullOrWhiteSpace(variantId))
                throw new ShopifyApiException("Shopify did not return a valid variant ID.");

            product.ShopifyProductId = productId;
            product.ShopifyVariantId = variantId;
            product.ShopifyHandle = remoteProduct.GetProperty("handle").GetString();
            await products.SaveShopifyMappingAsync();

            if (product.IsActive)
                await PublishToOnlineStoreAsync(product.ShopifyProductId, cancellationToken);

            return ServiceResult.Ok("Produk berhasil disinkronkan ke Shopify.");
        }
        catch (Exception ex) when (ex is ShopifyApiException or HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Shopify product sync failed for Fauzora product {ProductId}", product.Id);
            return ServiceResult.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult> ArchiveAsync(Product product, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(product.ShopifyProductId))
            return ServiceResult.Ok();
        if (!IsEnabled)
            return ServiceResult.Fail("Integrasi Shopify harus diaktifkan untuk mengarsipkan produk yang sudah disinkronkan.");

        try
        {
            options.Value.Validate();
            var variables = new
            {
                input = new { status = "ARCHIVED" },
                identifier = new { id = ToGlobalId("Product", product.ShopifyProductId) },
                synchronous = true
            };
            var data = await shopify.ExecuteAsync(ProductSetMutation, variables, cancellationToken);
            ThrowOnUserErrors(data.GetProperty("productSet"));
            return ServiceResult.Ok();
        }
        catch (Exception ex) when (ex is ShopifyApiException or HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Could not archive Shopify product for Fauzora product {ProductId}", product.Id);
            return ServiceResult.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult> SyncAllAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return ServiceResult.Fail("Aktifkan konfigurasi Shopify sebelum sinkronisasi.");

        var productList = await products.GetAllForShopifySyncAsync();
        var failures = new List<string>();
        var synced = 0;
        foreach (var product in productList)
        {
            var result = await SyncAsync(product, cancellationToken);
            if (result.Success) synced++;
            else failures.Add($"Produk #{product.Id}: {result.Message}");
        }

        return failures.Count == 0
            ? ServiceResult.Ok($"{synced} produk berhasil disinkronkan.")
            : ServiceResult.Fail($"{synced} produk berhasil; {failures.Count} gagal. {string.Join(" ", failures.Take(3))}");
    }

    private async Task PublishToOnlineStoreAsync(string productId, CancellationToken cancellationToken)
    {
        onlineStorePublicationId ??= await FindOnlineStorePublicationIdAsync(cancellationToken);
        var data = await shopify.ExecuteAsync(PublishMutation, new
        {
            id = ToGlobalId("Product", productId),
            publicationId = onlineStorePublicationId
        }, cancellationToken);
        ThrowOnUserErrors(data.GetProperty("publishablePublish"));
    }

    private async Task<string> FindOnlineStorePublicationIdAsync(CancellationToken cancellationToken)
    {
        var data = await shopify.ExecuteAsync(PublicationsQuery, cancellationToken: cancellationToken);
        var publications = data.GetProperty("publications").GetProperty("nodes").EnumerateArray();
        foreach (var publication in publications)
        {
            if (string.Equals(publication.GetProperty("name").GetString(), "Online Store", StringComparison.OrdinalIgnoreCase))
                return publication.GetProperty("id").GetString()!;
        }

        throw new ShopifyApiException("Shopify tidak memiliki publication 'Online Store' yang dapat digunakan.");
    }

    private static void ThrowOnUserErrors(JsonElement payload)
    {
        if (!payload.TryGetProperty("userErrors", out var errors) || errors.GetArrayLength() == 0)
            return;

        var messages = errors.EnumerateArray()
            .Select(error => error.TryGetProperty("message", out var message) ? message.GetString() : null)
            .Where(message => !string.IsNullOrWhiteSpace(message));
        throw new ShopifyApiException($"Shopify menolak perubahan produk: {string.Join(" ", messages)}");
    }

    private static string? ToGlobalId(string resource, string? legacyId) =>
        string.IsNullOrWhiteSpace(legacyId) ? null : $"gid://shopify/{resource}/{legacyId}";

    private static string? ToLegacyId(string? globalId) =>
        string.IsNullOrWhiteSpace(globalId) ? null : globalId[(globalId.LastIndexOf('/') + 1)..];
}
