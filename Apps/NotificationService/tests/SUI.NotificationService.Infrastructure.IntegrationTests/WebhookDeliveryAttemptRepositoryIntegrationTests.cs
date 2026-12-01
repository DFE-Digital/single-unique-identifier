using Azure.Data.Tables;
using Microsoft.Extensions.Logging.Abstractions;
using SUI.NotificationService.Infrastructure.Entities;
using SUI.NotificationService.Infrastructure.Repositories;
using SUI.NotificationService.Infrastructure.Utilities;

namespace SUI.NotificationService.Infrastructure.IntegrationTests;

public class WebhookDeliveryAttemptRepositoryIntegrationTests : IAsyncLifetime
{
    private readonly TableClient _tableClient;
    private readonly WebhookDeliveryAttemptRepository _sut;
    private readonly string _tableName;

    public WebhookDeliveryAttemptRepositoryIntegrationTests()
    {
        _tableName = $"TestAttempts{Guid.NewGuid():N}";
        _tableClient = new TableClient("UseDevelopmentStorage=true", _tableName);
        var logger = NullLogger<WebhookDeliveryAttemptRepository>.Instance;

        _sut = new WebhookDeliveryAttemptRepository(_tableClient, logger);
    }

    public async Task InitializeAsync()
    {
        await _tableClient.CreateIfNotExistsAsync();
    }

    public async Task DisposeAsync()
    {
        await _tableClient.DeleteAsync();
    }

    [Fact]
    public async Task GetAttemptCountAsync_ReturnsZero_WhenNoAttemptsRecorded()
    {
        // Act
        var count = await _sut.GetAttemptCountAsync("evt/missing", "sup/missing");

        // Assert
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_CreatesAndIncrementsPersistedCount_WithNormalisedKeys()
    {
        // Arrange
        var eventId = "evt/123";
        var supplierId = "sup#abc";
        var t1 = new DateTimeOffset(2026, 9, 2, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddMinutes(5);
        var t3 = t1.AddMinutes(10);

        // Act
        var count1 = await _sut.IncrementAttemptCountAsync(eventId, supplierId, t1);
        var count2 = await _sut.IncrementAttemptCountAsync(eventId, supplierId, t2);
        var count3 = await _sut.IncrementAttemptCountAsync(eventId, supplierId, t3);

        // Assert return values and read-back
        Assert.Equal(1, count1);
        Assert.Equal(2, count2);
        Assert.Equal(3, count3);
        Assert.Equal(3, await _sut.GetAttemptCountAsync(eventId, supplierId));

        // Assert raw persisted entity in Azurite
        var response = await _tableClient.GetEntityAsync<WebhookDeliveryAttemptEntity>(
            TableKeyNormaliser.Normalise(eventId),
            TableKeyNormaliser.Normalise(supplierId)
        );

        var entity = response.Value;
        Assert.Equal(eventId, entity.SourceEventId);
        Assert.Equal(supplierId, entity.SupplierId);
        Assert.Equal(3, entity.AttemptCount);
        Assert.Equal(t3, entity.LastAttemptedAt);
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_TracksAttemptsIndependently_PerSupplierAndEvent()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;

        // Act
        await _sut.IncrementAttemptCountAsync("evt-1", "sup-a", now);
        await _sut.IncrementAttemptCountAsync("evt-1", "sup-a", now);
        await _sut.IncrementAttemptCountAsync("evt-1", "sup-b", now);
        await _sut.IncrementAttemptCountAsync("evt-2", "sup-a", now);

        // Assert
        Assert.Equal(2, await _sut.GetAttemptCountAsync("evt-1", "sup-a"));
        Assert.Equal(1, await _sut.GetAttemptCountAsync("evt-1", "sup-b"));
        Assert.Equal(1, await _sut.GetAttemptCountAsync("evt-2", "sup-a"));
    }
}
