using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SUI.NotificationService.EndToEndTests.Stubs;

public sealed record CapturedWebhookRequest(
    string Method,
    string Path,
    string? ContentType,
    IReadOnlyDictionary<string, string> Headers,
    byte[] RawBody,
    string BodyText
);

/// <summary>
/// Lightweight in-process HTTPS Kestrel server that mimics a supplier webhook endpoint
/// using an ephemeral self-signed certificate on a random loopback port.
/// </summary>
public sealed class HttpsWebhookStubServer : IAsyncDisposable
{
    private const string WebhookPath = "/webhooks/lifecycle";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<CapturedWebhookRequest> _receivedRequests;
    private readonly ResponseStatusState _responseStatusState;

    private HttpsWebhookStubServer(
        WebApplication app,
        Uri endpointUri,
        X509Certificate2 serverCertificate,
        ConcurrentQueue<CapturedWebhookRequest> receivedRequests,
        ResponseStatusState responseStatusState
    )
    {
        _app = app;
        EndpointUri = endpointUri;
        ServerCertificate = serverCertificate;
        _receivedRequests = receivedRequests;
        _responseStatusState = responseStatusState;
    }

    public Uri EndpointUri { get; }
    public X509Certificate2 ServerCertificate { get; }

    public int ResponseStatusCode
    {
        get => _responseStatusState.StatusCode;
        set => _responseStatusState.StatusCode = value;
    }

    public IReadOnlyCollection<CapturedWebhookRequest> ReceivedRequests =>
        _receivedRequests.ToArray();

    public static async Task<HttpsWebhookStubServer> StartAsync(
        CancellationToken cancellationToken = default
    )
    {
        var serverCertificate = CreateEphemeralLoopbackCertificate();
        var receivedRequests = new ConcurrentQueue<CapturedWebhookRequest>();
        var responseStatusState = new ResponseStatusState(StatusCodes.Status202Accepted);
        WebApplication? app = null;

        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Listen(
                    IPAddress.Loopback,
                    0,
                    listenOptions =>
                    {
                        listenOptions.UseHttps(serverCertificate);
                    }
                );
            });

            app = builder.Build();

            app.MapPost(
                WebhookPath,
                async (HttpContext context) =>
                {
                    using var memoryStream = new MemoryStream();
                    await context.Request.Body.CopyToAsync(memoryStream, context.RequestAborted);
                    var rawBody = memoryStream.ToArray();

                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var header in context.Request.Headers)
                    {
                        headers[header.Key] = header.Value.ToString();
                    }

                    receivedRequests.Enqueue(
                        new CapturedWebhookRequest(
                            Method: context.Request.Method,
                            Path: context.Request.Path.ToString(),
                            ContentType: context.Request.ContentType,
                            Headers: headers,
                            RawBody: rawBody,
                            BodyText: Encoding.UTF8.GetString(rawBody)
                        )
                    );

                    context.Response.StatusCode = responseStatusState.StatusCode;
                }
            );

            await app.StartAsync(cancellationToken);

            var addresses = app
                .Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()
                ?.Addresses;

            var boundAddress =
                addresses?.FirstOrDefault()
                ?? throw new InvalidOperationException(
                    "Failed to determine Kestrel stub server address."
                );

            var endpointUri = new Uri(new Uri(boundAddress), WebhookPath);
            return new HttpsWebhookStubServer(
                app,
                endpointUri,
                serverCertificate,
                receivedRequests,
                responseStatusState
            );
        }
        catch
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            serverCertificate.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        ServerCertificate.Dispose();
    }

    private static X509Certificate2 CreateEphemeralLoopbackCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=127.0.0.1",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1
        );

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false)
        );
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false)
        );
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                [new Oid("1.3.6.1.5.5.7.3.1")], // Server Authentication
                false
            )
        );

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddDnsName("localhost");
        request.CertificateExtensions.Add(sanBuilder.Build());

        var notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
        var notAfter = DateTimeOffset.UtcNow.AddHours(1);

        using var ephemeralCert = request.CreateSelfSigned(notBefore, notAfter);
        var pfxBytes = ephemeralCert.Export(X509ContentType.Pfx);

        return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null);
    }

    private sealed class ResponseStatusState(int initialStatusCode)
    {
        private int _statusCode = initialStatusCode;

        public int StatusCode
        {
            get => Volatile.Read(ref _statusCode);
            set => Volatile.Write(ref _statusCode, value);
        }
    }
}
