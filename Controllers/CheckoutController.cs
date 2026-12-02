using Fauzora.Extensions;
using Fauzora.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fauzora.Controllers;

[Authorize(Roles = "Customer")]
public class CheckoutController(
    OrderService service,
    ShopifyCheckoutService shopifyCheckout,
    IOptions<ShopifyOptions> shopifyOptions) : Controller
{
    // Shopify is the only checkout path after the integration is enabled.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PlaceOrder(List<int>? selectedCartItemIds)
    {
        if (shopifyOptions.Value.Enabled)
        {
            var shopifyResult = await shopifyCheckout.CreateCartUrlAsync(
                User.GetUserId(),
                selectedCartItemIds ?? []);
            if (!shopifyResult.Success || string.IsNullOrWhiteSpace(shopifyResult.Url))
            {
                TempData["Error"] = shopifyResult.Message;
                return RedirectToAction("Index", "Cart");
            }

            return Redirect(shopifyResult.Url);
        }

        var result = await service.CheckoutAsync(User.GetUserId(), selectedCartItemIds ?? []);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return result.Success ? RedirectToAction("Index", "Order") : RedirectToAction("Index", "Cart");
    }
}
