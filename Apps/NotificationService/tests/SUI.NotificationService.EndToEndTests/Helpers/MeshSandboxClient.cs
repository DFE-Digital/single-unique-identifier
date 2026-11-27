using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SUI.NotificationService.EndToEndTests.Helpers;

public sealed record SeededMeshMessage(string MessageId, Guid BundleId, string NhsNumber);

/// <summary>
/// Lightweight MESH REST client for seeding messages into and inspecting the local
/// NHS MESH sandbox (https://localhost:8700) during end-to-end tests.
/// </summary>
public sealed class MeshSandboxClient : IDisposable
{
    private const string MeshAcceptMediaType = "application/vnd.mesh.v2+json";

    private readonly HttpClient _httpClient;
    private readonly string _mailboxId;
    private readonly string _mailboxPassword;
    private readonly string _sharedKey;

    public MeshSandboxClient(
        string baseUrl = "https://localhost:8700",
        string mailboxId = "X26ABC1",
        string mailboxPassword = "password",
        string sharedKey = "TestKey"
    )
    {
        _mailboxId = mailboxId;
        _mailboxPassword = mailboxPassword;
        _sharedKey = sharedKey;

        var baseUri = new Uri(baseUrl);
        if (!baseUri.IsLoopback)
        {
            throw new ArgumentException(
                "MeshSandboxClient may only connect to a loopback address.",
                nameof(baseUrl)
            );
        }

        var handler = new SocketsHttpHandler
        {
            SslOptions =
            {
                // Local MESH sandbox uses a self-signed certificate on localhost only.
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
            },
        };

        _httpClient = new HttpClient(handler) { BaseAddress = baseUri };
    }

    public async Task<SeededMeshMessage> SendPdsRecordChangeAsync(
        string nhsNumber,
        string workflowId = "PDSRECORDCHANGE_2",
        string versionId = "4",
        string eventNumber = "1",
        CancellationToken cancellationToken = default
    )
    {
        var bundleId = Guid.NewGuid();
        var parametersId = Guid.NewGuid();
        var timestamp = DateTimeOffset.UtcNow.ToString(
            "yyyy-MM-ddTHH:mm:ssZ",
            CultureInfo.InvariantCulture
        );

        var templatePath = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "pds-record-change-2-notification.template.json"
        );
        var payload = await File.ReadAllTextAsync(templatePath, cancellationToken);

        payload = payload
            .Replace("{{BUNDLE_ID}}", bundleId.ToString(), StringComparison.Ordinal)
            .Replace("{{TIMESTAMP}}", timestamp, StringComparison.Ordinal)
            .Replace("{{PARAMETERS_ID}}", parametersId.ToString(), StringComparison.Ordinal)
            .Replace("{{EVENT_NUMBER}}", eventNumber, StringComparison.Ordinal)
            .Replace("{{NHS_NUMBER}}", nhsNumber, StringComparison.Ordinal)
            .Replace("{{VERSION_ID}}", versionId, StringComparison.Ordinal);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/messageexchange/{_mailboxId}/outbox"
        );
        request.Headers.TryAddWithoutValidation("Authorization", BuildAuthorizationHeader());
        request.Headers.Add("mex-From", _mailboxId);
        request.Headers.Add("mex-To", _mailboxId);
        request.Headers.Add("mex-WorkflowID", workflowId);
        request.Headers.Add("mex-FileName", "pds-record-change-2.json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(MeshAcceptMediaType));
        request.Content = new StringContent(payload, Encoding.UTF8, "application/fhir+json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(responseJson);
        var messageId =
            document.RootElement.GetProperty("message_id").GetString()
            ?? throw new InvalidOperationException(
                "MESH sandbox response did not contain message_id."
            );

        return new SeededMeshMessage(messageId, bundleId, nhsNumber);
    }

    public async Task<IReadOnlyList<string>> GetInboxMessageIdsAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/messageexchange/{_mailboxId}/inbox"
        );
        request.Headers.TryAddWithoutValidation("Authorization", BuildAuthorizationHeader());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(MeshAcceptMediaType));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(responseJson);

        if (
            !document.RootElement.TryGetProperty("messages", out var messagesElement)
            || messagesElement.ValueKind != JsonValueKind.Array
        )
        {
            return [];
        }

        return
        [
            .. messagesElement
                .EnumerateArray()
                .Select(element => element.GetString())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Cast<string>(),
        ];
    }

    public async Task AcknowledgeMessageAsync(
        string messageId,
        CancellationToken cancellationToken = default
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            $"/messageexchange/{_mailboxId}/inbox/{messageId}/status/acknowledged"
        );
        request.Headers.TryAddWithoutValidation("Authorization", BuildAuthorizationHeader());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(MeshAcceptMediaType));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    private string BuildAuthorizationHeader()
    {
        var nonce = Guid.NewGuid().ToString();
        const int nonceCount = 1;
        var timestamp = DateTimeOffset.UtcNow.ToString(
            "yyyyMMddHHmm",
            CultureInfo.InvariantCulture
        );

        var message = $"{_mailboxId}:{nonce}:{nonceCount}:{_mailboxPassword}:{timestamp}";
        var hashBytes = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(_sharedKey),
            Encoding.UTF8.GetBytes(message)
        );
        var hash = Convert.ToHexString(hashBytes).ToLowerInvariant();

        return $"NHSMESH {_mailboxId}:{nonce}:{nonceCount}:{timestamp}:{hash}";
    }
}
