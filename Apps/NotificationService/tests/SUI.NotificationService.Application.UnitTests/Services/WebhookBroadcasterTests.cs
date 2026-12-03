using Azure;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SUI.NotificationService.Application.Exceptions;
using SUI.NotificationService.Application.Interfaces;
using SUI.NotificationService.Application.Models;
using SUI.NotificationService.Application.Services;

namespace SUI.NotificationService.Application.UnitTests.Services;

public class WebhookBroadcasterTests
{
    private readonly ISupplierWebhookRepository _supplierRepoMock;
    private readonly ISupplierWebhookDeliveryService _deliveryMock;
    private readonly IWebhookReceiptRepository _receiptRepoMock;
    private readonly IWebhookDeliveryAttemptRepository _attemptRepoMock;
    private readonly TimeProvider _timeMock;
    private readonly ILogger<WebhookBroadcaster> _loggerMock;
    private readonly WebhookBroadcaster _sut;

    public WebhookBroadcasterTests()
    {
        _supplierRepoMock = Substitute.For<ISupplierWebhookRepository>();
        _deliveryMock = Substitute.For<ISupplierWebhookDeliveryService>();
        _receiptRepoMock = Substitute.For<IWebhookReceiptRepository>();
        _attemptRepoMock = Substitute.For<IWebhookDeliveryAttemptRepository>();
        _timeMock = Substitute.For<TimeProvider>();
        _loggerMock = Substitute.For<ILogger<WebhookBroadcaster>>();

        // Force logging branches to execute for full coverage
        _loggerMock.IsEnabled(Arg.Any<LogLevel>()).Returns(true);

        _sut = new WebhookBroadcaster(
            _supplierRepoMock,
            _deliveryMock,
            _receiptRepoMock,
            _attemptRepoMock,
            _timeMock,
            _loggerMock
        );
    }

    [Fact]
    public async Task BroadcastBatchAsync_ReturnsEmpty_WhenNoEnabledSuppliers()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        Assert.Empty(results);
        await _deliveryMock.DidNotReceiveWithAnyArgs().DeliverAsync(default!, default);
    }

    [Fact]
    public async Task BroadcastBatchAsync_ReturnsAggregateResultWithSuccess_OnSuccessfulDelivery()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _attemptRepoMock
            .GetAttemptCountAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(0);
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(notification.EventId, result.EventId);
        Assert.Equal(notification.MessageId, result.MessageId);
        Assert.Equal(1, result.TotalEnabledSuppliers);
        Assert.Equal(1, result.NewlySuccessful);
        Assert.Equal(0, result.FailedDeliveries);
        Assert.Equal(0, result.SkippedPreviouslyAcknowledged);
        Assert.Equal(0, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        var endpointResult = Assert.Single(result.EndpointResults);
        Assert.Equal("sup-1", endpointResult.SupplierId);
        Assert.Equal(DeliveryOutcome.Success, endpointResult.Outcome);

        // Assert Mocks: Verify HTTP call was made with AttemptNumber 1, receipt was saved, and no failure attempt was recorded
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r =>
                    r.EndpointUrl == "https://url" && r.AttemptNumber == 1
                ),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock
            .Received(1)
            .AddAsync(Arg.Any<WebhookDeliveryReceipt>(), Arg.Any<CancellationToken>());
        await _attemptRepoMock
            .DidNotReceiveWithAnyArgs()
            .IncrementAttemptCountAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task BroadcastBatchAsync_ReturnsAggregateResultWithSkipped_WhenReceiptAlreadyExists()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(true);

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(0, result.NewlySuccessful);
        Assert.Equal(1, result.SkippedPreviouslyAcknowledged);
        Assert.Equal(0, result.FailedDeliveries);
        Assert.Equal(0, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        var endpointResult = Assert.Single(result.EndpointResults);
        Assert.Equal("sup-1", endpointResult.SupplierId);
        Assert.Equal(DeliveryOutcome.SkippedPreviouslyAcknowledged, endpointResult.Outcome);

        // Assert Mocks: Verify no HTTP call, no receipt write, and no attempt store calls were made
        await _deliveryMock.DidNotReceiveWithAnyArgs().DeliverAsync(default!, default);
        await _receiptRepoMock.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _attemptRepoMock
            .DidNotReceiveWithAnyArgs()
            .GetAttemptCountAsync(default!, default!, default);
        await _attemptRepoMock
            .DidNotReceiveWithAnyArgs()
            .IncrementAttemptCountAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task BroadcastBatchAsync_ReturnsAggregateResultWithFailure_WhenDeliveryFailsWithRetryableError()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.RetryableFailure,
                    true,
                    503,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(1, result.FailedDeliveries);
        Assert.Equal(1, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        var endpointResult = Assert.Single(result.EndpointResults);
        Assert.Equal("sup-1", endpointResult.SupplierId);
        Assert.Equal(DeliveryOutcome.RetryableFailure, endpointResult.Outcome);

        // Assert Mocks: Verify HTTP call was attempted, attempt count incremented, and no receipt was saved
        await _deliveryMock
            .Received(1)
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>());
        await _attemptRepoMock
            .Received(1)
            .IncrementAttemptCountAsync(
                notification.EventId.ToString(),
                "sup-1",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task BroadcastBatchAsync_ReturnsAggregateResultWithFailure_WhenDeliveryFailsWithPermanentError()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.PermanentFailure,
                    true,
                    404,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(1, result.FailedDeliveries);
        Assert.Equal(1, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        var endpointResult = Assert.Single(result.EndpointResults);
        Assert.Equal("sup-1", endpointResult.SupplierId);
        Assert.Equal(DeliveryOutcome.PermanentFailure, endpointResult.Outcome);

        // Assert Mocks: Verify HTTP call was attempted, attempt count incremented, and no receipt was saved
        await _deliveryMock
            .Received(1)
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>());
        await _attemptRepoMock
            .Received(1)
            .IncrementAttemptCountAsync(
                notification.EventId.ToString(),
                "sup-1",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task BroadcastBatchAsync_IncrementsAttemptNumber_AcrossConsecutiveFailedDeliveries()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var notification = CreateNotification(eventId);
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");
        var recordedAttempts = 0;

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        // Simulate stateful attempt store
        _attemptRepoMock
            .GetAttemptCountAsync(eventId.ToString(), "sup-1", Arg.Any<CancellationToken>())
            .Returns(_ => recordedAttempts);
        _attemptRepoMock
            .IncrementAttemptCountAsync(
                eventId.ToString(),
                "sup-1",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(_ => ++recordedAttempts);

        // First two deliveries fail, third succeeds
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.RetryableFailure,
                    true,
                    503,
                    false,
                    false,
                    TimeSpan.Zero
                ),
                new WebhookDeliveryResult(
                    DeliveryOutcome.RetryableFailure,
                    true,
                    503,
                    false,
                    false,
                    TimeSpan.Zero
                ),
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        await _sut.BroadcastBatchAsync([notification], CancellationToken.None);
        await _sut.BroadcastBatchAsync([notification], CancellationToken.None);
        await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var requests = _deliveryMock
            .ReceivedCalls()
            .Select(c => (WebhookDeliveryRequest)c.GetArguments()[0]!)
            .ToList();

        Assert.Equal(3, requests.Count);
        Assert.Equal(1, requests[0].AttemptNumber);
        Assert.Equal(2, requests[1].AttemptNumber);
        Assert.Equal(3, requests[2].AttemptNumber);

        // Only the two failed deliveries should increment the stored count
        await _attemptRepoMock
            .Received(2)
            .IncrementAttemptCountAsync(
                eventId.ToString(),
                "sup-1",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock
            .Received(1)
            .AddAsync(Arg.Any<WebhookDeliveryReceipt>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BroadcastBatchAsync_GeneratesSameDeliveryId_ForSameEventAndSupplier()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var notification = CreateNotification(eventId);
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        await _sut.BroadcastBatchAsync([notification], CancellationToken.None);
        await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var calls = _deliveryMock.ReceivedCalls().ToList();
        var request1 = (WebhookDeliveryRequest)calls[0].GetArguments()[0]!;
        var request2 = (WebhookDeliveryRequest)calls[1].GetArguments()[0]!;

        Assert.Equal(request1.DeliveryId, request2.DeliveryId);
    }

    [Fact]
    public async Task BroadcastBatchAsync_PropagatesException_WhenReceiptStoreFailsAfterSuccessfulDelivery()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook("sup-1", "https://url", true, "1", "secret", "key-1");

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Receipt Store goes down or throws an unexpected error
        _receiptRepoMock
            .AddAsync(Arg.Any<WebhookDeliveryReceipt>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException(500, "Azure Table Storage is down"));

        // Act & Assert
        // The Orchestrator MUST fail and should NOT Acknowledge the MESH message
        await Assert.ThrowsAsync<RequestFailedException>(() =>
            _sut.BroadcastBatchAsync([notification], CancellationToken.None)
        );
    }

    [Fact]
    public async Task BroadcastBatchAsync_HandlesMixedBroadcast_SkippingOneAndRetryingAnother()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplierSkipped = new SupplierWebhook(
            "sup-skipped",
            "https://url1",
            true,
            "1",
            "secret1",
            "key-1"
        );
        var supplierRetried = new SupplierWebhook(
            "sup-retried",
            "https://url2",
            true,
            "1",
            "secret2",
            "key-2"
        );

        _supplierRepoMock
            .GetAllEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([supplierSkipped, supplierRetried]);

        // Setup Receipt Store: True for the first supplier, False for the second
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), "sup-skipped", Arg.Any<CancellationToken>())
            .Returns(true);
        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), "sup-retried", Arg.Any<CancellationToken>())
            .Returns(false);

        // Retried supplier had 2 prior failures, so this should be attempt 3
        _attemptRepoMock
            .GetAttemptCountAsync(Arg.Any<string>(), "sup-retried", Arg.Any<CancellationToken>())
            .Returns(2);

        // Retried one succeeds
        _deliveryMock
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url2"),
                Arg.Any<CancellationToken>()
            )
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(2, result.TotalEnabledSuppliers);
        Assert.Equal(1, result.NewlySuccessful);
        Assert.Equal(1, result.SkippedPreviouslyAcknowledged);
        Assert.Equal(0, result.FailedDeliveries);
        Assert.Equal(0, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        Assert.Equal(2, result.EndpointResults.Count);
        Assert.Contains(
            result.EndpointResults,
            e =>
                e.SupplierId == "sup-skipped"
                && e.Outcome == DeliveryOutcome.SkippedPreviouslyAcknowledged
        );
        Assert.Contains(
            result.EndpointResults,
            e => e.SupplierId == "sup-retried" && e.Outcome == DeliveryOutcome.Success
        );

        // Assert Mocks: Skipped Supplier was NEVER called
        await _deliveryMock
            .DidNotReceive()
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url1"),
                Arg.Any<CancellationToken>()
            );

        // Assert Mocks: Retried Supplier WAS called with AttemptNumber 3
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r =>
                    r.EndpointUrl == "https://url2" && r.AttemptNumber == 3
                ),
                Arg.Any<CancellationToken>()
            );

        // Assert Mocks: Receipt WAS saved for the retried supplier
        await _receiptRepoMock
            .Received(1)
            .AddAsync(
                Arg.Is<WebhookDeliveryReceipt>(r => r.SupplierId == "sup-retried"),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task BroadcastBatchAsync_ContinuesDeliveryToOtherSuppliers_WhenOneSupplierFails()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplierFailed = new SupplierWebhook(
            "sup-failed",
            "https://url1",
            true,
            "1",
            "secret1",
            "key-1"
        );
        var supplierSuccess = new SupplierWebhook(
            "sup-success",
            "https://url2",
            true,
            "1",
            "secret2",
            "key-2"
        );

        _supplierRepoMock
            .GetAllEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([supplierFailed, supplierSuccess]);

        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        _deliveryMock
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url1"),
                Arg.Any<CancellationToken>()
            )
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.PermanentFailure,
                    true,
                    404,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        _deliveryMock
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url2"),
                Arg.Any<CancellationToken>()
            )
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(2, result.TotalEnabledSuppliers);
        Assert.Equal(1, result.NewlySuccessful);
        Assert.Equal(1, result.FailedDeliveries);
        Assert.Equal(1, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        Assert.Equal(2, result.EndpointResults.Count);
        Assert.Contains(
            result.EndpointResults,
            e => e.SupplierId == "sup-failed" && e.Outcome == DeliveryOutcome.PermanentFailure
        );
        Assert.Contains(
            result.EndpointResults,
            e => e.SupplierId == "sup-success" && e.Outcome == DeliveryOutcome.Success
        );

        // Assert Mocks: Delivery continued to the second supplier despite the first one failing
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url1"),
                Arg.Any<CancellationToken>()
            );
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url2"),
                Arg.Any<CancellationToken>()
            );

        // Assert Mocks: Attempt count incremented ONLY for the failed supplier
        await _attemptRepoMock
            .Received(1)
            .IncrementAttemptCountAsync(
                notification.EventId.ToString(),
                "sup-failed",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            );
        await _attemptRepoMock
            .DidNotReceive()
            .IncrementAttemptCountAsync(
                Arg.Any<string>(),
                "sup-success",
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>()
            );

        // Assert Mocks: Receipt was ONLY saved for the successful one
        await _receiptRepoMock
            .Received(1)
            .AddAsync(
                Arg.Is<WebhookDeliveryReceipt>(r => r.SupplierId == "sup-success"),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock
            .DidNotReceive()
            .AddAsync(
                Arg.Is<WebhookDeliveryReceipt>(r => r.SupplierId == "sup-failed"),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task BroadcastBatchAsync_ContinuesDeliveryToOtherSuppliers_WhenOneSupplierThrowsExceptionDuringDelivery()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplierThrows = new SupplierWebhook(
            "sup-throws",
            "https://url1",
            true,
            "1",
            "bad-secret-ref",
            "key-1"
        );
        var supplierSuccess = new SupplierWebhook(
            "sup-success",
            "https://url2",
            true,
            "1",
            "good-secret-ref",
            "key-2"
        );

        _supplierRepoMock
            .GetAllEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([supplierThrows, supplierSuccess]);

        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        // First supplier throws the expected custom exception
        _deliveryMock
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url1"),
                Arg.Any<CancellationToken>()
            )
            .ThrowsAsync(new WebhookSecretRetrievalException("Key Vault Secret Not Found"));

        // Second supplier succeeds normally
        _deliveryMock
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url2"),
                Arg.Any<CancellationToken>()
            )
            .Returns(
                new WebhookDeliveryResult(
                    DeliveryOutcome.Success,
                    true,
                    202,
                    false,
                    false,
                    TimeSpan.Zero
                )
            );

        // Act
        var results = await _sut.BroadcastBatchAsync([notification], CancellationToken.None);

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(2, result.TotalEnabledSuppliers);
        Assert.Equal(1, result.NewlySuccessful);
        Assert.Equal(1, result.FailedDeliveries);
        Assert.Equal(1, result.EndpointsRequiringNewDeliveryAttempt);

        // Assert Individual Endpoint Results
        Assert.Equal(2, result.EndpointResults.Count);
        Assert.Contains(
            result.EndpointResults,
            e => e.SupplierId == "sup-throws" && e.Outcome == DeliveryOutcome.PermanentFailure
        );
        Assert.Contains(
            result.EndpointResults,
            e => e.SupplierId == "sup-success" && e.Outcome == DeliveryOutcome.Success
        );

        // Assert Mocks: Delivery continued to the second supplier despite the first one throwing
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url1"),
                Arg.Any<CancellationToken>()
            );
        await _deliveryMock
            .Received(1)
            .DeliverAsync(
                Arg.Is<WebhookDeliveryRequest>(r => r.EndpointUrl == "https://url2"),
                Arg.Any<CancellationToken>()
            );

        // Assert Mocks: Secret retrieval failure happened before HTTP dispatch, so attempt count was NOT incremented
        await _attemptRepoMock
            .DidNotReceiveWithAnyArgs()
            .IncrementAttemptCountAsync(default!, default!, default, default);

        // Assert Mocks: Receipt was ONLY saved for the successful one
        await _receiptRepoMock
            .Received(1)
            .AddAsync(
                Arg.Is<WebhookDeliveryReceipt>(r => r.SupplierId == "sup-success"),
                Arg.Any<CancellationToken>()
            );
        await _receiptRepoMock
            .DidNotReceive()
            .AddAsync(
                Arg.Is<WebhookDeliveryReceipt>(r => r.SupplierId == "sup-throws"),
                Arg.Any<CancellationToken>()
            );
    }

    [Fact]
    public async Task BroadcastBatchAsync_PropagatesUnexpectedExceptions_DuringDelivery()
    {
        // Arrange
        var notification = CreateNotification(Guid.NewGuid());
        var supplier = new SupplierWebhook(
            "sup-throws",
            "https://url1",
            true,
            "1",
            "secret",
            "key-1"
        );

        _supplierRepoMock.GetAllEnabledAsync(Arg.Any<CancellationToken>()).Returns([supplier]);

        _receiptRepoMock
            .ExistsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(false);

        // Simulate an UNEXPECTED programming bug (e.g. a NullReferenceException or standard InvalidOperationException)
        _deliveryMock
            .DeliverAsync(Arg.Any<WebhookDeliveryRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(
                new InvalidOperationException("Some unexpected bug in the delivery service")
            );

        // Act & Assert
        // The Orchestrator MUST fail and propagate the exception so the job visibly crashes
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sut.BroadcastBatchAsync([notification], CancellationToken.None)
        );
    }

    private static PdsRecordChangeNotification CreateNotification(Guid eventId) =>
        new(
            "mesh-id",
            "9000000009",
            eventId,
            LifecycleEventType.PdsRecordChanged,
            DateTimeOffset.UtcNow
        );
}
