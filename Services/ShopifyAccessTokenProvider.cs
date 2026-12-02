using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Fauzora.Services;

public sealed class ShopifyAccessTokenProvider(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<ShopifyOptions> options)
{
    private readonly SemaphoreSlim tokenLock = new(1, 1);

    public async Task<string> GetAsync(CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        settings.Validate();
        var cacheKey = $"shopify-access-token:{settings.ShopDomain}:{settings.ClientId}";
        if (cache.TryGetValue<string>(cacheKey, out var cachedToken) && cachedToken is not null)
            return cachedToken;

        await tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue<string>(cacheKey, out cachedToken) && cachedToken is not null)
                return cachedToken;

            var client = httpClientFactory.CreateClient("ShopifyAuth");
            using var response = await client.PostAsync(
                $"https://{settings.ShopDomain}/admin/oauth/access_token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = settings.ClientId,
                    ["client_secret"] = settings.ClientSecret,
                    ["grant_type"] = "client_credentials"
                }),
                cancellationToken);

            if (!response.IsSuccessStatusCode)
                throw new ShopifyApiException($"Shopify token request failed with HTTP {(int)response.StatusCode}.");

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: cancellationToken);
            if (string.IsNullOrWhiteSpace(token?.AccessToken) || token.ExpiresIn <= 0)
                throw new ShopifyApiException("Shopify returned an invalid access token response.");

            cache.Set(cacheKey, token.AccessToken, TimeSpan.FromSeconds(Math.Max(60, token.ExpiresIn - 120)));
            return token.AccessToken;
        }
        finally
        {
            tokenLock.Release();
        }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = "";

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
