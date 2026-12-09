using System.IO.Abstractions;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SUI.GetAnIdentifier.API.Configuration;
using SUI.GetAnIdentifier.API.Middleware;
using SUI.GetAnIdentifier.Application.Interfaces;
using SUI.GetAnIdentifier.Application.Services;
using SUI.GetAnIdentifier.Infrastructure;
using SUI.GetAnIdentifier.Infrastructure.Factories;
using SUI.GetAnIdentifier.Infrastructure.Interfaces;
using SUI.GetAnIdentifier.Infrastructure.Services;

var builder = FunctionsApplication.CreateBuilder(args);

builder.Services.LoadSettings(builder.Configuration);

var vaultUriValue = builder.Configuration["KeyVault:VaultUri"];

// Load secrets from settings if key vault uri is not configured
if (string.IsNullOrWhiteSpace(vaultUriValue))
    builder.Services.LoadSecretsFromSettings(builder.Configuration);
else if (
    !Uri.TryCreate(vaultUriValue, UriKind.Absolute, out var vaultUri)
    || vaultUri.Scheme != Uri.UriSchemeHttps
)
    throw new InvalidOperationException("KeyVault:VaultUri must be an absolute https:// URI.");
else
    builder.Configuration.AddAzureKeyVault(
        new SecretClient(vaultUri, new DefaultAzureCredential()),
        new GetAnIdKeyVaultSecretManager()
    );

// Register OpenID Connect ConfigurationManager as a Singleton to cache public keys across function invocations
builder.Services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<AuthSettings>>().Value;

    var logger = sp.GetRequiredService<ILogger<Program>>();
    if (logger.IsEnabled(LogLevel.Information))
        logger.LogInformation(
            "Using OIDC Discovery URL: {OidcDiscoveryUrl}",
            settings.OidcDiscoveryUrl
        );

    return new ConfigurationManager<OpenIdConnectConfiguration>(
        settings.OidcDiscoveryUrl,
        new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = true }
    );
});

// Third-party and framework services
builder.Services.AddHealthChecks();
builder.Services.AddLogging();
builder.Services.AddSingleton<IFileSystem, FileSystem>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton(x =>
{
    var connectionString =
        builder.Configuration["AzureWebJobsStorage"]
        ?? throw new InvalidOperationException(
            "Missing required configuration value 'AzureWebJobsStorage'."
        );
    var containerName =
        builder.Configuration["AuditStorage:ContainerName"]
        ?? throw new InvalidOperationException(
            "Missing required configuration value 'AuditStorage:ContainerName'."
        );
    return new BlobContainerClient(connectionString, containerName);
});

// Infrastructure & Middleware services
builder.Services.AddSingleton<IFhirClientFactory, FhirClientFactory>();
builder.Services.AddSingleton<IFhirService, FhirService>();
builder.Services.AddSingleton<IFhirAuthTokenService, FhirAuthTokenService>();
builder.Services.AddSingleton<IAuditService, AuditService>();
builder.Services.AddSingleton<IAuthContextFactory, AuthContextFactory>();

// Application services
builder.Services.AddSingleton<IGetAnIdentifierService, GetAnIdentifierService>();

// Middleware pipeline
builder.UseMiddleware<AuditMiddleware>();
builder.UseMiddleware<JwtAuthMiddleware>();

// HTTP Clients
builder.Services.AddHttpClient(
    "nhs-auth-api",
    (sp, client) =>
    {
        // Using the strongly-typed, validated configuration
        var config = sp.GetRequiredService<IOptions<AuthTokenServiceConfig>>().Value;
        client.BaseAddress = new Uri(config.NHS_DIGITAL_TOKEN_URL);
    }
);

await builder.Build().RunAsync();
