using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Fauzora.Services;

public sealed class ShopifyGraphQlClient(
    IHttpClientFactory httpClientFactory,
    ShopifyAccessTokenProvider tokenProvider,
    IOptions<ShopifyOptions> options)
{
    public async Task<JsonElement> ExecuteAsync(
        string query,
        object? variables = null,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        settings.Validate();
        var token = await tokenProvider.GetAsync(cancellationToken);
        var client = httpClientFactory.CreateClient("ShopifyAdmin");
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://{settings.ShopDomain}/admin/api/{settings.ApiVersion}/graphql.json")
        {
            Content = JsonContent.Create(new { query, variables })
        };
        request.Headers.Add("X-Shopify-Access-Token", token);

        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new ShopifyApiException($"Shopify GraphQL request failed with HTTP {(int)response.StatusCode}.");

        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (root.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
        {
            var messages = errors.EnumerateArray()
                .Select(error => error.TryGetProperty("message", out var message) ? message.GetString() : null)
                .Where(message => !string.IsNullOrWhiteSpace(message));
            throw new ShopifyApiException($"Shopify GraphQL error: {string.Join(" ", messages)}");
        }

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new ShopifyApiException("Shopify GraphQL response did not contain data.");
        return data.Clone();
    }
}
