using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SUI.NotificationService.Infrastructure.Entities;
using SUI.NotificationService.Infrastructure.Repositories;

namespace SUI.NotificationService.Infrastructure.UnitTests.Repositories;

public class WebhookDeliveryAttemptRepositoryTests
{
    private readonly TableClient _tableClientMock;
    private readonly ILogger<WebhookDeliveryAttemptRepository> _loggerMock;
    private readonly WebhookDeliveryAttemptRepository _sut;

    public WebhookDeliveryAttemptRepositoryTests()
    {
        _tableClientMock = Substitute.For<TableClient>();
        _loggerMock = Substitute.For<ILogger<WebhookDeliveryAttemptRepository>>();
        _loggerMock.IsEnabled(Arg.Any<LogLevel>()).Returns(true);

        _sut = new WebhookDeliveryAttemptRepository(_tableClientMock, _loggerMock);
    }

    [Fact]
    public async Task GetAttemptCountAsync_ReturnsZero_WhenEntityDoesNotExist()
    {
        // Arrange
        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new RequestFailedException(404, "Not Found"));

        // Act
        var count = await _sut.GetAttemptCountAsync("evt-1", "sup-1");

        // Assert
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task GetAttemptCountAsync_ReturnsStoredCount_UsingNormalisedKeys()
    {
        // Arrange
        var entity = new WebhookDeliveryAttemptEntity { AttemptCount = 3 };
        var responseMock = Substitute.For<Response<WebhookDeliveryAttemptEntity>>();
        responseMock.Value.Returns(entity);

        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                "EVT_1",
                "SUP_1",
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromResult(responseMock));

        // Act
        var count = await _sut.GetAttemptCountAsync("evt/1", "sup#1");

        // Assert
        Assert.Equal(3, count);
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_AddsNewEntityWithCountOne_WhenEntityDoesNotExist()
    {
        // Arrange
        var attemptedAt = DateTimeOffset.UtcNow;

        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                "EVT_1",
                "SUP_1",
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new RequestFailedException(404, "Not Found"));

        // Act
        var newCount = await _sut.IncrementAttemptCountAsync("evt/1", "sup#1", attemptedAt);

        // Assert
        Assert.Equal(1, newCount);
        await _tableClientMock
            .Received(1)
            .AddEntityAsync(
                Arg.Is<WebhookDeliveryAttemptEntity>(e =>
                    e.PartitionKey == "EVT_1"
                    && e.RowKey == "SUP_1"
                    && e.SourceEventId == "evt/1"
                    && e.SupplierId == "sup#1"
                    && e.AttemptCount == 1
                    && e.LastAttemptedAt == attemptedAt
                ),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_UpdatesExistingEntityWithETag_WhenEntityExists()
    {
        // Arrange
        var attemptedAt = DateTimeOffset.UtcNow;
        var etag = new ETag("W/\"datetime'2026-09-07T00%3A00%3A00.0000000Z'\"");
        var existingEntity = new WebhookDeliveryAttemptEntity
        {
            PartitionKey = "EVT_1",
            RowKey = "SUP_1",
            SourceEventId = "evt/1",
            SupplierId = "sup#1",
            AttemptCount = 2,
            ETag = etag,
        };

        var responseMock = Substitute.For<Response<WebhookDeliveryAttemptEntity>>();
        responseMock.Value.Returns(existingEntity);

        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                "EVT_1",
                "SUP_1",
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromResult(responseMock));

        // Act
        var newCount = await _sut.IncrementAttemptCountAsync("evt/1", "sup#1", attemptedAt);

        // Assert
        Assert.Equal(3, newCount);
        await _tableClientMock
            .Received(1)
            .UpdateEntityAsync(
                Arg.Is<WebhookDeliveryAttemptEntity>(e =>
                    e.AttemptCount == 3 && e.LastAttemptedAt == attemptedAt
                ),
                etag,
                TableUpdateMode.Replace,
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_RetriesAndSucceeds_OnOptimisticConcurrencyConflict()
    {
        // Arrange
        var attemptedAt = DateTimeOffset.UtcNow;
        var firstEntity = new WebhookDeliveryAttemptEntity
        {
            PartitionKey = "EVT_1",
            RowKey = "SUP_1",
            AttemptCount = 1,
            ETag = new ETag("etag-1"),
        };
        var refreshedEntity = new WebhookDeliveryAttemptEntity
        {
            PartitionKey = "EVT_1",
            RowKey = "SUP_1",
            AttemptCount = 2,
            ETag = new ETag("etag-2"),
        };

        var response1 = Substitute.For<Response<WebhookDeliveryAttemptEntity>>();
        response1.Value.Returns(firstEntity);
        var response2 = Substitute.For<Response<WebhookDeliveryAttemptEntity>>();
        response2.Value.Returns(refreshedEntity);

        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                "EVT_1",
                "SUP_1",
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromResult(response1), Task.FromResult(response2));

        _tableClientMock
            .UpdateEntityAsync(
                Arg.Any<WebhookDeliveryAttemptEntity>(),
                new ETag("etag-1"),
                TableUpdateMode.Replace,
                Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new RequestFailedException(412, "Precondition Failed"));

        // Act
        var newCount = await _sut.IncrementAttemptCountAsync("evt/1", "sup#1", attemptedAt);

        // Assert
        Assert.Equal(3, newCount);
        await _tableClientMock
            .Received(1)
            .UpdateEntityAsync(
                Arg.Is<WebhookDeliveryAttemptEntity>(e => e.AttemptCount == 3),
                new ETag("etag-2"),
                TableUpdateMode.Replace,
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task IncrementAttemptCountAsync_ThrowsInvalidOperationException_WhenConcurrencyRetriesExhausted()
    {
        // Arrange
        var existingEntity = new WebhookDeliveryAttemptEntity
        {
            PartitionKey = "EVT_1",
            RowKey = "SUP_1",
            AttemptCount = 1,
            ETag = new ETag("stale-etag"),
        };

        var responseMock = Substitute.For<Response<WebhookDeliveryAttemptEntity>>();
        responseMock.Value.Returns(existingEntity);

        _tableClientMock
            .GetEntityAsync<WebhookDeliveryAttemptEntity>(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromResult(responseMock));

        _tableClientMock
            .UpdateEntityAsync(
                Arg.Any<WebhookDeliveryAttemptEntity>(),
                Arg.Any<ETag>(),
                TableUpdateMode.Replace,
                Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new RequestFailedException(412, "Precondition Failed"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sut.IncrementAttemptCountAsync("evt/1", "sup#1", DateTimeOffset.UtcNow)
        );
    }
}
