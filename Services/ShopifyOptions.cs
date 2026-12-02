namespace Fauzora.Services;

public sealed class ShopifyOptions
{
    public const string SectionName = "Shopify";
    public bool Enabled { get; set; }
    public string ShopDomain { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string LocationId { get; set; } = "";
    public string ApiVersion { get; set; } = "2026-10";

    public void Validate()
    {
        if (!Enabled) throw new InvalidOperationException("Integrasi Shopify belum diaktifkan.");
        if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(ClientSecret))
            throw new InvalidOperationException("Shopify ClientId dan ClientSecret belum dikonfigurasi.");
        if (string.IsNullOrWhiteSpace(LocationId))
            throw new InvalidOperationException("Shopify LocationId belum dikonfigurasi.");
        if (!LocationId.StartsWith("gid://shopify/Location/", StringComparison.Ordinal))
            throw new InvalidOperationException("Shopify LocationId harus memakai format GID gid://shopify/Location/...");
        if (!Uri.TryCreate($"https://{ShopDomain}", UriKind.Absolute, out var shopUri) ||
            !shopUri.Host.Equals(ShopDomain, StringComparison.OrdinalIgnoreCase) ||
            !shopUri.Host.EndsWith(".myshopify.com", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(shopUri.UserInfo) || shopUri.AbsolutePath != "/")
            throw new InvalidOperationException("Shopify ShopDomain harus berupa subdomain *.myshopify.com tanpa skema atau path.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(ApiVersion, "^20\\d{2}-\\d{2}$"))
            throw new InvalidOperationException("Format Shopify ApiVersion tidak valid.");
    }

    public bool IsReady => Enabled &&
        !string.IsNullOrWhiteSpace(ShopDomain) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret) &&
        !string.IsNullOrWhiteSpace(LocationId);
}
