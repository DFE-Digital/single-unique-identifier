namespace SUI.NotificationService.Application.Interfaces;

public interface IWebhookDeliveryAttemptRepository
{
    Task<int> GetAttemptCountAsync(
        string sourceEventId,
        string supplierId,
        CancellationToken cancellationToken = default
    );

    Task<int> IncrementAttemptCountAsync(
        string sourceEventId,
        string supplierId,
        DateTimeOffset attemptedAt,
        CancellationToken cancellationToken = default
    );
}
