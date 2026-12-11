using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SUI.GetAnIdentifier.API.Configuration;
using SUI.GetAnIdentifier.Infrastructure;

namespace SUI.GetAnIdentifier.API.UnitTests.Configuration;

public class StartupConfigurationValidationTests
{
    private static ServiceProvider BuildServiceProviderWithConfig(
        Dictionary<string, string?> inMemorySettings
    )
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(inMemorySettings)
            .Build();

        var services = new ServiceCollection();

        services.LoadSettings(configuration);
        services.LoadSecretsFromSettings(configuration);

        return services.BuildServiceProvider();
    }

    // Helper to generate a valid RSA private key dynamically for the tests
    private static string GenerateValidRsaPem()
    {
        using var rsa = RSA.Create();
        return rsa.ExportRSAPrivateKeyPem();
    }

    [Fact]
    public void AuthSettings_ThrowsValidationException_WhenMissingRequiredValues()
    {
        // Arrange - Missing OIDC Issuer & Audience
        var settings = new Dictionary<string, string?>
        {
            { $"{AuthSettings.SectionName}:OidcDiscoveryUrl", "https://valid.com/.well-known" },
            { $"{AuthSettings.SectionName}:AccessTokenUrl", "https://valid.com/token" },
            { $"{AuthSettings.SectionName}:OauthScope", "valid.scope" },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<JwtSecrets>>().Value
        );

        Assert.Contains("OIDC Issuer is required", exception.Message);
        Assert.Contains("OIDC Audience is required", exception.Message);
    }

    [Fact]
    public void AuthSettings_ThrowsValidationException_WhenUrlIsMalformed()
    {
        // Arrange - Malformed OIDC URL
        var settings = new Dictionary<string, string?>
        {
            { $"{AuthSettings.SectionName}:Issuer", "test-issuer" },
            { $"{AuthSettings.SectionName}:Audience", "test-audience" },
            { $"{AuthSettings.SectionName}:OidcDiscoveryUrl", "not-a-valid-url" }, // INVALID
            { $"{AuthSettings.SectionName}:AccessTokenUrl", "https://valid.com/token" },
            { $"{AuthSettings.SectionName}:OauthScope", "valid.scope" },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<AuthSettings>>().Value
        );

        Assert.Contains("OIDC Discovery URL must be a valid URL", exception.Message);
    }

    [Fact]
    public void AuthTokenServiceConfig_ThrowsValidationException_WhenMissingNhsSecrets()
    {
        // Arrange - Missing Private Key and KID
        var settings = new Dictionary<string, string?>
        {
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID", "client-123" },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_FHIR_ENDPOINT",
                "https://valid.com/fhir"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_TOKEN_URL",
                "https://valid.com/token"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES",
                "5"
            },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<PdsSecrets>>().Value
        );

        Assert.Contains("NHS Digital Private Key is required", exception.Message);
        Assert.Contains("NHS Digital Key ID (KID) is required", exception.Message);
    }

    [Fact]
    public void AuthTokenServiceConfig_ThrowsValidationException_WhenUrlsAreMalformed()
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID", "client-123" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID", "kid-123" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY", "secret" },
            { $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_FHIR_ENDPOINT", "not-a-url" }, // INVALID
            { $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_TOKEN_URL", "also-not-a-url" }, // INVALID
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES",
                "5"
            },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<AuthTokenServiceConfig>>().Value
        );

        Assert.Contains("NHS Digital FHIR Endpoint must be a valid URL", exception.Message);
        Assert.Contains("NHS Digital Token URL must be a valid URL", exception.Message);
    }

    [Fact]
    public void Configurations_ResolveSuccessfully_WhenAllValid()
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            // JWT Secrets
            { $"{JwtSecrets.SectionName}:Issuer", "https://valid.com/issuer" },
            { $"{JwtSecrets.SectionName}:Audience", "audience" },
            // Auth Settings
            { $"{AuthSettings.SectionName}:OidcDiscoveryUrl", "https://valid.com/.well-known" },
            { $"{AuthSettings.SectionName}:AccessTokenUrl", "https://valid.com/token" },
            { $"{AuthSettings.SectionName}:OauthScope", "scope/.default" },
            // PDS Secrets
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID", "client-123" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID", "kid-123" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY", GenerateValidRsaPem() },
            // Auth Token Service Config
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_FHIR_ENDPOINT",
                "https://valid.com/fhir"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_TOKEN_URL",
                "https://valid.com/token"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES",
                "5"
            },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act
        var jwtSecrets = provider.GetRequiredService<IOptions<JwtSecrets>>().Value;
        var authSettings = provider.GetRequiredService<IOptions<AuthSettings>>().Value;
        var pdsSecrets = provider.GetRequiredService<IOptions<PdsSecrets>>().Value;
        var nhsConfig = provider.GetRequiredService<IOptions<AuthTokenServiceConfig>>().Value;

        // Assert - No exceptions thrown and validation passed
        Assert.NotNull(jwtSecrets);
        Assert.NotNull(authSettings);
        Assert.NotNull(pdsSecrets);
        Assert.NotNull(nhsConfig);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("http://insecure.com/auth")] // Fails HTTPS check
    [InlineData("/relative/path")] // Fails Absolute URI check
    public void AuthSettings_ThrowsValidationException_WhenIssuerIsNotAbsoluteHttpsUri(
        string invalidIssuer
    )
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            { $"{JwtSecrets.SectionName}:Issuer", invalidIssuer },
            { $"{JwtSecrets.SectionName}:Audience", "audience" },
            { $"{AuthSettings.SectionName}:OidcDiscoveryUrl", "https://valid.com/.well-known" },
            { $"{AuthSettings.SectionName}:AccessTokenUrl", "https://valid.com/token" },
            { $"{AuthSettings.SectionName}:OauthScope", "valid.scope" },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<JwtSecrets>>().Value
        );

        Assert.Contains("OIDC Issuer must be an absolute HTTPS URI", exception.Message);
    }

    [Fact]
    public void AuthTokenServiceConfig_ThrowsValidationException_WhenPrivateKeyIsMalformed()
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID", "client-id" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID", "kid" },
            // Pass a malformed string instead of a valid PEM
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY", "not-a-valid-pem" },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_FHIR_ENDPOINT",
                "https://valid.com/"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_TOKEN_URL",
                "https://valid.com/token"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES",
                "5"
            },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act & Assert
        var exception = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<PdsSecrets>>().Value
        );

        Assert.Contains(
            "NHS Digital private key must be a valid PEM-encoded RSA private key.",
            exception.Message
        );
    }

    [Fact]
    public void AuthTokenServiceConfig_ResolvesSuccessfully_WhenPrivateKeyIsValidRSA()
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID", "client-id" },
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID", "kid" },
            // Use the helper to pass a mathematically valid RSA key
            { $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY", GenerateValidRsaPem() },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_FHIR_ENDPOINT",
                "https://valid.com/"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_TOKEN_URL",
                "https://valid.com/token"
            },
            {
                $"{AuthTokenServiceConfig.SectionName}:NHS_DIGITAL_ACCESS_TOKEN_EXPIRES_IN_MINUTES",
                "5"
            },
        };

        var provider = BuildServiceProviderWithConfig(settings);

        // Act
        var secrets = provider.GetRequiredService<IOptions<PdsSecrets>>().Value;

        // Assert
        Assert.NotNull(secrets.NHS_DIGITAL_PRIVATE_KEY);
        Assert.StartsWith("-----BEGIN RSA PRIVATE KEY-----", secrets.NHS_DIGITAL_PRIVATE_KEY);
    }

    [Fact]
    public async Task StartAsync_ThrowsOptionsValidationException_WhenConfigurationIsInvalid()
    {
        // Arrange - Provide an invalid configuration (e.g., malformed Issuer)
        var invalidSettings = new Dictionary<string, string?>
        {
            { $"{JwtSecrets.SectionName}:Issuer", "not-a-valid-url" },
            { $"{JwtSecrets.SectionName}:Audience", "audience" },
            { $"{AuthSettings.SectionName}:OidcDiscoveryUrl", "https://valid.com/.well-known" },
            { $"{AuthSettings.SectionName}:AccessTokenUrl", "https://valid.com/token" },
        };

        var hostBuilder = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(configBuilder =>
            {
                configBuilder.AddInMemoryCollection(invalidSettings);
            })
            .ConfigureServices(
                (context, services) =>
                {
                    // Wire up the EXACT same extension methods used by Program.cs
                    services.LoadSettings(context.Configuration);
                    services.LoadSecretsFromSettings(context.Configuration);
                }
            );

        using var host = hostBuilder.Build();

        // Act & Assert
        // The Host startup process runs all registered validators. If multiple configurations
        // are invalid (or completely missing, as in this test), it wraps them all in an AggregateException.
        var aggregateException = await Assert.ThrowsAsync<AggregateException>(() =>
            host.StartAsync()
        );

        // Flatten the aggregate to make it easy to inspect all the inner validation errors
        var flatExceptions = aggregateException.Flatten();

        // Verify that at least one of the inner exceptions is our expected OptionsValidationException
        // containing the specific OIDC Issuer message.
        Assert.Contains(
            flatExceptions.InnerExceptions,
            ex =>
                ex is OptionsValidationException
                && ex.Message.Contains("OIDC Issuer must be an absolute HTTPS URI")
        );
    }
}
