using System.Security.Cryptography;
using System.Text;
using Fauzora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Fauzora.Controllers;

[ApiController]
[AllowAnonymous]
[Route("webhooks/shopify/orders-paid")]
public sealed class ShopifyWebhookController(
    ShopifyOrderImportService orders,
    IOptions<ShopifyOptions> options,
    ILogger<ShopifyWebhookController> logger) : ControllerBase
{
    private const int MaximumPayloadBytes = 2 * 1024 * 1024;

    [HttpPost]
    [IgnoreAntiforgeryToken]
    [RequestSizeLimit(MaximumPayloadBytes)]
    public async Task<IActionResult> OrdersPaid(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsReady)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var topic = Request.Headers["X-Shopify-Topic"].ToString();
        var shopDomain = Request.Headers["X-Shopify-Shop-Domain"].ToString();
        var webhookId = Request.Headers["X-Shopify-Webhook-Id"].ToString();
        var signature = Request.Headers["X-Shopify-Hmac-Sha256"].ToString();
        if (!string.Equals(topic, "orders/paid", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(shopDomain, settings.ShopDomain, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(webhookId) ||
            !TryReadSignature(signature, out var suppliedSignature))
            return Unauthorized();

        await using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > MaximumPayloadBytes)
            return StatusCode(StatusCodes.Status413PayloadTooLarge);

        var rawBody = buffer.ToArray();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(settings.ClientSecret));
        var expectedSignature = hmac.ComputeHash(rawBody);
        if (suppliedSignature.Length != expectedSignature.Length ||
            !CryptographicOperations.FixedTimeEquals(suppliedSignature, expectedSignature))
            return Unauthorized();

        try
        {
            var imported = await orders.ImportPaidOrderAsync(
                webhookId,
                Encoding.UTF8.GetString(rawBody),
                cancellationToken);
            return Ok(new { imported, duplicate = !imported });
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Shopify sent an invalid orders/paid payload for webhook {WebhookId}", webhookId);
            return BadRequest();
        }
        catch (ShopifyApiException ex)
        {
            logger.LogWarning(ex, "Could not import Shopify order from webhook {WebhookId}", webhookId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool TryReadSignature(string signature, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(signature);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
