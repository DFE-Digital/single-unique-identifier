using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using SUI.GetAnIdentifier.Infrastructure.Services;
using SUI.GetAnIdentifier.Infrastructure.UnitTests.Utility;

namespace SUI.GetAnIdentifier.Infrastructure.UnitTests.Services;

public class FhirAuthTokenServiceTests
{
    private readonly IOptions<AuthTokenServiceConfig> _subOptions;
    private readonly IOptions<PdsSecrets> _subSecrets;
    private readonly ILogger<FhirAuthTokenService> _subLogger;
    private readonly IHttpClientFactory _subHttpClientFactory;
    private readonly MockHttpMessageHandler _mockHttpMessageHandler;

    private const string DummyToken = "a.dummy.token";
    private const string DummyClientId = "test-client-id";
    private const string DummyKid = "test-kid";

    public FhirAuthTokenServiceTests()
    {
        _subOptions = Substitute.For<IOptions<AuthTokenServiceConfig>>();
        _subSecrets = Substitute.For<IOptions<PdsSecrets>>();
        _subLogger = Substitute.For<ILogger<FhirAuthTokenService>>();
        _subHttpClientFactory = Substitute.For<IHttpClientFactory>();

        _subOptions.Value.Returns(
            new AuthTokenServiceConfig
            {
                NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES = 5,
                NHS_DIGITAL_FHIR_ENDPOINT = "https://test.dummyfhir.api/fhir",
                NHS_DIGITAL_TOKEN_URL = "https://test.dummynhs.api/token",
            }
        );

        _subSecrets.Value.Returns(
            new PdsSecrets
            {
                NHS_DIGITAL_PRIVATE_KEY = GenerateDummyPrivateKey(),
                NHS_DIGITAL_KID = DummyKid,
                NHS_DIGITAL_CLIENT_ID = DummyClientId,
            }
        );

        _mockHttpMessageHandler = new MockHttpMessageHandler();

        var httpClient = new HttpClient(_mockHttpMessageHandler)
        {
            BaseAddress = new Uri("https://test.auth.api/"),
        };

        _subHttpClientFactory.CreateClient("nhs-auth-api").Returns(httpClient);

        _subLogger.IsEnabled(LogLevel.Information).Returns(true);
    }

    private static string GenerateDummyPrivateKey()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        return rsa.ExportRSAPrivateKeyPem();
    }

    private FhirAuthTokenService CreateService()
    {
        return new FhirAuthTokenService(
            _subOptions,
            _subSecrets,
            _subLogger,
            _subHttpClientFactory
        );
    }

    [Fact]
    public async Task GetBearerToken_FirstCall_InitializesAndFetchesNewToken()
    {
        // Arrange
        var service = CreateService();

        // Act
        var token = await service.GetBearerToken(CancellationToken.None);

        // Assert
        Assert.Equal(DummyToken, token);
        Assert.Equal(1, _mockHttpMessageHandler.NumberOfCalls);

        // Verify Logging sanitization - ensures raw Kid and ClientId are NOT dumped into the template
        _subLogger
            .Received(1)
            .Log(
                LogLevel.Information,
                Arg.Any<EventId>(),
                Arg.Is<object>(o =>
                    o != null
                    && o.ToString()
                        == "FhirAuthTokenService Initializing. NHS_DIGITAL Key details (clientId, kid) successfully loaded."
                ),
                null,
                Arg.Any<Func<object, Exception?, string>>()
            );
    }

    [Fact]
    public async Task GetBearerToken_SecondCall_ReturnsCachedToken()
    {
        // Arrange
        var service = CreateService();
        await service.GetBearerToken(CancellationToken.None);

        // Act
        var token = await service.GetBearerToken(CancellationToken.None);

        // Assert
        Assert.Equal(DummyToken, token);
        Assert.Equal(1, _mockHttpMessageHandler.NumberOfCalls);
    }

    [Fact]
    public async Task GetBearerToken_WhenTokenIsExpired_FetchesNewToken()
    {
        // Arrange
        _mockHttpMessageHandler.ExpiresInSeconds = 1;
        var service = CreateService();

        // Act
        await service.GetBearerToken(CancellationToken.None);
        await Task.Delay(1100); // Wait for token to expire
        _mockHttpMessageHandler.ExpiresInSeconds = 300;

        var token = await service.GetBearerToken(CancellationToken.None);

        // Assert
        Assert.Equal(DummyToken, token);
        Assert.Equal(2, _mockHttpMessageHandler.NumberOfCalls);
    }

    [Fact]
    public async Task GetBearerToken_ConcurrentCalls_OnlyFetchesTokenOnce()
    {
        // Arrange
        var service = CreateService();
        const int taskCount = 100;
        var tasks = new List<Task<string>>();

        // Act
        for (var i = 0; i < taskCount; i++)
        {
            tasks.Add(service.GetBearerToken(CancellationToken.None));
        }
        var results = await Task.WhenAll(tasks);

        // Assert
        Assert.All(results, token => Assert.Equal(DummyToken, token));
        Assert.Equal(1, _mockHttpMessageHandler.NumberOfCalls);
    }

    [Fact]
    public async Task GetBearerToken_TokenEndpointFails_ThrowsHttpRequestExceptionAndSanitizesLog()
    {
        // Arrange
        var mockHttpErrorHandler = new MockHttpMessageHandler
        {
            StatusCode = HttpStatusCode.Unauthorized,
        };

        var errorHttpClient = new HttpClient(mockHttpErrorHandler)
        {
            BaseAddress = new Uri("https://test.auth.api/"),
        };
        _subHttpClientFactory.CreateClient("nhs-auth-api").Returns(errorHttpClient);

        var service = CreateService();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.GetBearerToken(CancellationToken.None)
        );

        // Verify exception message is sanitized (does not contain the raw downstream response body)
        Assert.Equal("Authentication failed. Status: Unauthorized", ex.Message);

        // Verify Logging sanitization - ensures raw error content is NOT templated
        _subLogger
            .Received(1)
            .Log(
                LogLevel.Error,
                Arg.Any<EventId>(),
                Arg.Is<object>(o =>
                    o != null
                    && o.ToString() == "Authentication failed with status code Unauthorized."
                ),
                null,
                Arg.Any<Func<object, Exception?, string>>()
            );
    }
}
