using Azure;
using Azure.Data.Tables;

namespace SUI.NotificationService.Infrastructure.Entities;

public class WebhookDeliveryAttemptEntity : ITableEntity
{
    public string PartitionKey { get; set; } = string.Empty; // Normalised SourceEventId
    public string RowKey { get; set; } = string.Empty; // Normalised SupplierId
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }

    public string SourceEventId { get; set; } = string.Empty;
    public string SupplierId { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public DateTimeOffset LastAttemptedAt { get; set; }
}
