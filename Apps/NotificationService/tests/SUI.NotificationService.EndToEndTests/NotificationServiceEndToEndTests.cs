using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using SUI.NotificationService.Application.Interfaces;
using SUI.NotificationService.Application.Models;
using SUI.NotificationService.EndToEndTests.Helpers;
using SUI.NotificationService.EndToEndTests.Stubs;
using SUI.NotificationService.Infrastructure.Entities;
using SUI.NotificationService.Infrastructure.Repositories;
using SUI.NotificationService.Infrastructure.Utilities;
using SUI.NotificationService.Webhooks;

namespace SUI.NotificationService.EndToEndTests;

[Trait("Category", "EndToEnd")]
public sealed class NotificationServiceEndToEndTests : IAsyncLifetime
{
    private const string AzuriteConnectionString = "UseDevelopmentStorage=true";
    private const string TestKeyId = "e2e-key-1";

    private readonly string _suppliersTableName;
    private readonly string _receiptsTableName;
    private readonly string _attemptsTableName;
    private readonly TableClient _suppliersTableClient;
    private readonly TableClient _receiptsTableClient;
    private readonly TableClient _attemptsTableClient;
    private readonly string _testNhsNumber = GenerateValidTestNhsNumber();
    private readonly string _supplierId = $"e2e-supplier-{Guid.NewGuid():N}";
    private readonly string _secretKeyVaultRef = $"e2e-secret-{Guid.NewGuid():N}";
    private readonly string _webhookSecretBase64 = Convert.ToBase64String(
        RandomNumberGenerator.GetBytes(32)
    );

    private HttpsWebhookStubServer? _webhookStub;
    private string? _seededMessageId;
    private string? _seededEventId;

    public NotificationServiceEndToEndTests()
    {
        var runSuffix = Guid.NewGuid().ToString("N")[..12];
        _suppliersTableName = $"E2ESuppliers{runSuffix}";
        _receiptsTableName = $"E2EReceipts{runSuffix}";
        _attemptsTableName = $"E2EAttempts{runSuffix}";

        var tableServiceClient = new TableServiceClient(AzuriteConnectionString);
        _suppliersTableClient = tableServiceClient.GetTableClient(_suppliersTableName);
        _receiptsTableClient = tableServiceClient.GetTableClient(_receiptsTableName);
        _attemptsTableClient = tableServiceClient.GetTableClient(_attemptsTableName);
    }

    public async Task InitializeAsync()
    {
        await _suppliersTableClient.CreateIfNotExistsAsync();
        await _receiptsTableClient.CreateIfNotExistsAsync();
        await _attemptsTableClient.CreateIfNotExistsAsync();

        _webhookStub = await HttpsWebhookStubServer.StartAsync();

        try
        {
            var supplierRepo = new SupplierWebhookRepository(
                _suppliersTableClient,
                NullLogger<SupplierWebhookRepository>.Instance
            );

            var testSupplier = new SupplierWebhook(
                supplierId: _supplierId,
                endpointUrl: _webhookStub.EndpointUri.ToString(),
                isEnabled: true,
                contractVersion: "1",
                secretKeyVaultReference: _secretKeyVaultRef,
                keyId: TestKeyId
            );

            await supplierRepo.AddAsync(testSupplier);
        }
        catch
        {
            await _webhookStub.DisposeAsync();
            _webhookStub = null;
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        try
        {
            await TryDeleteTableAsync(_suppliersTableClient);
            await TryDeleteTableAsync(_receiptsTableClient);
            await TryDeleteTableAsync(_attemptsTableClient);

            if (_seededMessageId is not null)
            {
                try
                {
                    using var meshSandboxClient = new MeshSandboxClient();
                    var remainingMessages = await meshSandboxClient.GetInboxMessageIdsAsync();
                    if (remainingMessages.Contains(_seededMessageId, StringComparer.Ordinal))
                    {
                        await meshSandboxClient.AcknowledgeMessageAsync(_seededMessageId);
                    }
                }
                catch (Exception)
                {
                    // Best-effort cleanup so a failed assertion does not mask the original failure.
                }
            }
        }
        finally
        {
            if (_webhookStub is not null)
            {
                await _webhookStub.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task ShouldDeliverSignedWebhookPersistReceiptAndRemoveMeshMessage_WhenValidNotificationIsQueued()
    {
        // Arrange: seed a realistic pds-record-change-2 notification into the MESH sandbox
        using var meshSandboxClient = new MeshSandboxClient();
        var seeded = await meshSandboxClient.SendPdsRecordChangeAsync(_testNhsNumber);
        _seededMessageId = seeded.MessageId;
        _seededEventId = seeded.BundleId.ToString();

        var inboxBefore = await meshSandboxClient.GetInboxMessageIdsAsync();
        Assert.Contains(seeded.MessageId, inboxBefore);

        var expectedCertHash = _webhookStub!.ServerCertificate.GetCertHash(
            HashAlgorithmName.SHA256
        );

        // Act: run one full Notification Service execution using the production host wiring
        var exitCode = await RunNotificationServiceAsync(expectedCertHash);

        // Assert 1: execution completed cleanly
        Assert.Equal(NotificationServiceExitCodes.Success, exitCode);

        // Assert 2: stub webhook received the signed delivery with expected payload
        var matchingRequest = Assert.Single(
            _webhookStub.ReceivedRequests,
            req => req.BodyText.Contains(_seededEventId, StringComparison.OrdinalIgnoreCase)
        );

        Assert.Equal("POST", matchingRequest.Method);
        Assert.Equal(
            "application/vnd.dfe.sui.lifecycle-notification.v1+json",
            matchingRequest.ContentType
        );
        Assert.Equal(TestKeyId, matchingRequest.Headers["X-SUI-Key-ID"]);
        Assert.Equal("1", matchingRequest.Headers["X-SUI-Delivery-Attempt"]);
        Assert.True(Guid.TryParse(matchingRequest.Headers["X-Correlation-ID"], out _));

        var deliveryIdHeader = matchingRequest.Headers["X-SUI-Delivery-ID"];
        var timestampHeader = matchingRequest.Headers["X-SUI-Timestamp"];
        var signatureHeader = matchingRequest.Headers["X-SUI-Signature-256"];

        var expectedSignature = ComputeExpectedSignature(
            timestampHeader,
            deliveryIdHeader,
            matchingRequest.RawBody,
            _webhookSecretBase64
        );
        Assert.Equal(expectedSignature, signatureHeader);

        using var payloadDoc = JsonDocument.Parse(matchingRequest.RawBody);
        Assert.Equal(_seededEventId, payloadDoc.RootElement.GetProperty("eventId").GetString());
        Assert.Equal(
            "pdsRecordChanged",
            payloadDoc.RootElement.GetProperty("eventType").GetString()
        );
        Assert.Equal(
            _testNhsNumber,
            payloadDoc.RootElement.GetProperty("affectedNhsNumber").GetString()
        );

        // Assert 3: delivery receipt was persisted in Azurite Table Storage
        var receiptResponse =
            await _receiptsTableClient.GetEntityAsync<WebhookDeliveryReceiptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        var receipt = receiptResponse.Value;
        Assert.Equal(_seededEventId, receipt.SourceEventId);
        Assert.Equal(_supplierId, receipt.SupplierId);
        Assert.Equal(Guid.Parse(deliveryIdHeader), receipt.DeliveryId);
        Assert.Equal(202, receipt.HttpStatusCode);

        var attemptResponse =
            await _attemptsTableClient.GetEntityIfExistsAsync<WebhookDeliveryAttemptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        Assert.False(attemptResponse.HasValue);

        // Assert 4: MESH mailbox message was acknowledged and removed from the inbox
        var inboxAfter = await meshSandboxClient.GetInboxMessageIdsAsync();
        Assert.DoesNotContain(seeded.MessageId, inboxAfter);
    }

    // Test is using 503 but could be any 5xx or 429 to simulate a retryable failure from the supplier webhook.
    [Fact]
    public async Task ShouldNotPersistReceiptAndLeaveMeshMessageUnacknowledged_WhenWebhookReturnsServiceUnavailable()
    {
        // Arrange: configure the stub supplier endpoint to reject deliveries with a retryable 503
        _webhookStub!.ResponseStatusCode = StatusCodes.Status503ServiceUnavailable;

        using var meshSandboxClient = new MeshSandboxClient();
        var seeded = await meshSandboxClient.SendPdsRecordChangeAsync(_testNhsNumber);
        _seededMessageId = seeded.MessageId;
        _seededEventId = seeded.BundleId.ToString();

        var inboxBefore = await meshSandboxClient.GetInboxMessageIdsAsync();
        Assert.Contains(seeded.MessageId, inboxBefore);

        var expectedCertHash = _webhookStub.ServerCertificate.GetCertHash(HashAlgorithmName.SHA256);

        // Act: run one full Notification Service execution using the production host wiring
        var exitCode = await RunNotificationServiceAsync(expectedCertHash);

        // Assert 1: execution completed cleanly
        Assert.Equal(NotificationServiceExitCodes.Success, exitCode);

        // Assert 2: delivery was attempted against the stub webhook
        Assert.Single(
            _webhookStub.ReceivedRequests,
            req => req.BodyText.Contains(_seededEventId, StringComparison.OrdinalIgnoreCase)
        );

        // Assert 3: no delivery receipt was persisted, and failed attempt count was recorded as 1
        var receiptResponse =
            await _receiptsTableClient.GetEntityIfExistsAsync<WebhookDeliveryReceiptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        Assert.False(receiptResponse.HasValue);

        var attemptResponse =
            await _attemptsTableClient.GetEntityAsync<WebhookDeliveryAttemptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        Assert.Equal(1, attemptResponse.Value.AttemptCount);

        // Assert 4: MESH mailbox message remains unacknowledged for retry on the next run
        var inboxAfter = await meshSandboxClient.GetInboxMessageIdsAsync();
        Assert.Contains(seeded.MessageId, inboxAfter);
    }

    [Fact]
    public async Task ShouldIncrementDeliveryAttemptHeaderAndPersistReceiptOnRecovery_WhenWebhookFailsThenRecovers()
    {
        // Arrange: start with the stub returning a retryable 503
        _webhookStub!.ResponseStatusCode = StatusCodes.Status503ServiceUnavailable;

        using var meshSandboxClient = new MeshSandboxClient();
        var seeded = await meshSandboxClient.SendPdsRecordChangeAsync(_testNhsNumber);
        _seededMessageId = seeded.MessageId;
        _seededEventId = seeded.BundleId.ToString();

        var expectedCertHash = _webhookStub.ServerCertificate.GetCertHash(HashAlgorithmName.SHA256);

        // Act: two failed runs followed by a recovered 202 run
        Assert.Equal(
            NotificationServiceExitCodes.Success,
            await RunNotificationServiceAsync(expectedCertHash)
        );
        Assert.Equal(
            NotificationServiceExitCodes.Success,
            await RunNotificationServiceAsync(expectedCertHash)
        );

        _webhookStub.ResponseStatusCode = StatusCodes.Status202Accepted;

        Assert.Equal(
            NotificationServiceExitCodes.Success,
            await RunNotificationServiceAsync(expectedCertHash)
        );

        // Assert 1: all three requests arrived with incrementing X-SUI-Delivery-Attempt and stable X-SUI-Delivery-ID
        var matchingRequests = _webhookStub
            .ReceivedRequests.Where(req =>
                req.BodyText.Contains(_seededEventId, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();

        Assert.Equal(3, matchingRequests.Count);
        Assert.Equal("1", matchingRequests[0].Headers["X-SUI-Delivery-Attempt"]);
        Assert.Equal("2", matchingRequests[1].Headers["X-SUI-Delivery-Attempt"]);
        Assert.Equal("3", matchingRequests[2].Headers["X-SUI-Delivery-Attempt"]);

        var stableDeliveryId = matchingRequests[0].Headers["X-SUI-Delivery-ID"];
        Assert.Equal(stableDeliveryId, matchingRequests[1].Headers["X-SUI-Delivery-ID"]);
        Assert.Equal(stableDeliveryId, matchingRequests[2].Headers["X-SUI-Delivery-ID"]);

        // Assert 2: attempts table recorded the 2 failed attempts and receipt table recorded the 202 acknowledgement
        var attemptResponse =
            await _attemptsTableClient.GetEntityAsync<WebhookDeliveryAttemptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        Assert.Equal(2, attemptResponse.Value.AttemptCount);

        var receiptResponse =
            await _receiptsTableClient.GetEntityAsync<WebhookDeliveryReceiptEntity>(
                TableKeyNormaliser.Normalise(_seededEventId),
                TableKeyNormaliser.Normalise(_supplierId)
            );
        Assert.Equal(202, receiptResponse.Value.HttpStatusCode);

        // Assert 3: MESH message was acknowledged and removed after recovery
        var inboxAfter = await meshSandboxClient.GetInboxMessageIdsAsync();
        Assert.DoesNotContain(seeded.MessageId, inboxAfter);
    }

    private Task<int> RunNotificationServiceAsync(byte[] expectedCertHash) =>
        NotificationServiceRunner.RunAsync(() =>
        {
            // Pin local sandbox/Azurite settings via command-line args so they take the highest
            // precedence before AddMeshKeyVaultConfiguration and AddNotificationServiceInfrastructure
            // run, preventing ambient shell env vars or user secrets from targeting Azure or NHS INT.
            var builder = NotificationServiceHost.CreateBuilder([
                "--environment",
                "Development",
                "--KeyVault:VaultUri=",
                "--TableStorage:ServiceUri=",
                $"--TableStorage:SupplierWebhooksTableName={_suppliersTableName}",
                $"--TableStorage:WebhookReceiptsTableName={_receiptsTableName}",
                $"--TableStorage:WebhookDeliveryAttemptsTableName={_attemptsTableName}",
                $"--ConnectionStrings:TableStorage={AzuriteConnectionString}",
                "--NhsMeshConfig:MailboxBaseUrl=https://localhost:8700",
                "--NhsMeshConfig:SharedKey=TestKey",
                "--NhsMeshConfig:MailboxId=X26ABC1",
                "--NhsMeshConfig:MailboxPassword=password",
                "--NhsMeshConfig:AcceptLocalDevCert=true",
            ]);

            builder.Services.Replace(
                ServiceDescriptor.Singleton<IWebhookSecretClient>(
                    new InMemoryWebhookSecretClient(
                        new Dictionary<string, string>
                        {
                            [_secretKeyVaultRef] = _webhookSecretBase64,
                        }
                    )
                )
            );

            // Mutate the production SocketsHttpHandler in-place (preserving AllowAutoRedirect = false)
            // to trust only this test run's ephemeral stub certificate by SHA-256 thumbprint.
            builder
                .Services.AddHttpClient<
                    ISupplierWebhookDeliveryService,
                    SupplierWebhookDeliveryService
                >()
                .ConfigurePrimaryHttpMessageHandler(
                    (handler, _) =>
                    {
                        if (handler is SocketsHttpHandler socketsHandler)
                        {
                            socketsHandler.SslOptions.RemoteCertificateValidationCallback = (
                                _,
                                cert,
                                _,
                                _
                            ) =>
                                cert is not null
                                && cert.GetCertHash(HashAlgorithmName.SHA256)
                                    .SequenceEqual(expectedCertHash);
                        }
                    }
                );

            return builder.Build();
        });

    private static string GenerateValidTestNhsNumber()
    {
        // Generate a unique 10-digit Modulus-11 valid NHS number in the 999 test range
        // so deduplication never collides with pre-existing manual test messages in mesh_sandbox.
        while (true)
        {
            var digits = new int[9];
            digits[0] = 9;
            digits[1] = 9;
            digits[2] = 9;
            for (var i = 3; i < 9; i++)
            {
                digits[i] = RandomNumberGenerator.GetInt32(0, 10);
            }

            var sum = 0;
            for (var i = 0; i < 9; i++)
            {
                sum += digits[i] * (10 - i);
            }

            var remainder = sum % 11;
            var checkDigit = 11 - remainder;
            if (checkDigit == 11)
            {
                checkDigit = 0;
            }

            if (checkDigit == 10)
            {
                continue;
            }

            return string.Concat(digits) + checkDigit;
        }
    }

    private static string ComputeExpectedSignature(
        string timestamp,
        string deliveryId,
        byte[] rawBody,
        string secretBase64
    )
    {
        var prefixBytes = Encoding.ASCII.GetBytes($"{timestamp}.{deliveryId}.");
        var signedBytes = new byte[prefixBytes.Length + rawBody.Length];
        Buffer.BlockCopy(prefixBytes, 0, signedBytes, 0, prefixBytes.Length);
        Buffer.BlockCopy(rawBody, 0, signedBytes, prefixBytes.Length, rawBody.Length);

        var secretBytes = Convert.FromBase64String(secretBase64);
        var hash = HMACSHA256.HashData(secretBytes, signedBytes);
        return "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task TryDeleteTableAsync(TableClient tableClient)
    {
        try
        {
            await tableClient.DeleteAsync();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Already absent; nothing to clean up.
        }
    }
}
