using System.ComponentModel.DataAnnotations;

namespace Fauzora.Models;

public class ShopifyWebhookReceipt
{
    [Key, StringLength(128)]
    public string WebhookId { get; set; } = "";

    [Required, StringLength(100)]
    public string Topic { get; set; } = "";

    [Required, StringLength(100)]
    public string ShopifyOrderId { get; set; } = "";

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
