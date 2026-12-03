using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using SUI.NotificationService.Application.Interfaces;
using SUI.NotificationService.Infrastructure.Entities;
using SUI.NotificationService.Infrastructure.Utilities;

namespace SUI.NotificationService.Infrastructure.Repositories;

public class WebhookDeliveryAttemptRepository(
    TableClient tableClient,
    ILogger<WebhookDeliveryAttemptRepository> logger
) : IWebhookDeliveryAttemptRepository
{
    private const int MaxConcurrencyRetries = 3;

    public async Task<int> GetAttemptCountAsync(
        string sourceEventId,
        string supplierId,
        CancellationToken cancellationToken = default
    )
    {
        var partitionKey = TableKeyNormaliser.Normalise(sourceEventId);
        var rowKey = TableKeyNormaliser.Normalise(supplierId);

        try
        {
            var response = await tableClient.GetEntityAsync<WebhookDeliveryAttemptEntity>(
                partitionKey,
                rowKey,
                select: ["AttemptCount"],
                cancellationToken: cancellationToken
            );

            return response.Value.AttemptCount;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return 0;
        }
    }

    public async Task<int> IncrementAttemptCountAsync(
        string sourceEventId,
        string supplierId,
        DateTimeOffset attemptedAt,
        CancellationToken cancellationToken = default
    )
    {
        var partitionKey = TableKeyNormaliser.Normalise(sourceEventId);
        var rowKey = TableKeyNormaliser.Normalise(supplierId);
        RequestFailedException? lastConflict = null;

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            try
            {
                return await TryIncrementOnceAsync(
                    partitionKey,
                    rowKey,
                    sourceEventId,
                    supplierId,
                    attemptedAt,
                    cancellationToken
                );
            }
            catch (RequestFailedException ex) when (ex.Status is 409 or 412)
            {
                lastConflict = ex;

                if (attempt < MaxConcurrencyRetries && logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(
                        ex,
                        "Concurrency conflict incrementing delivery attempt for Event {EventId} and Supplier {SupplierId} (retry {Retry}/{MaxRetries}).",
                        sourceEventId,
                        supplierId,
                        attempt,
                        MaxConcurrencyRetries
                    );
                }
            }
        }

        throw new InvalidOperationException(
            $"Failed to increment delivery attempt count for Event '{sourceEventId}' and Supplier '{supplierId}' after {MaxConcurrencyRetries} attempts.",
            lastConflict
        );
    }

    private async Task<int> TryIncrementOnceAsync(
        string partitionKey,
        string rowKey,
        string sourceEventId,
        string supplierId,
        DateTimeOffset attemptedAt,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var response = await tableClient.GetEntityAsync<WebhookDeliveryAttemptEntity>(
                partitionKey,
                rowKey,
                cancellationToken: cancellationToken
            );

            var entity = response.Value;
            entity.AttemptCount++;
            entity.LastAttemptedAt = attemptedAt;

            await tableClient.UpdateEntityAsync(
                entity,
                entity.ETag,
                TableUpdateMode.Replace,
                cancellationToken
            );

            return entity.AttemptCount;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            var newEntity = new WebhookDeliveryAttemptEntity
            {
                PartitionKey = partitionKey,
                RowKey = rowKey,
                SourceEventId = sourceEventId,
                SupplierId = supplierId,
                AttemptCount = 1,
                LastAttemptedAt = attemptedAt,
            };

            await tableClient.AddEntityAsync(newEntity, cancellationToken);
            return 1;
        }
    }
}
