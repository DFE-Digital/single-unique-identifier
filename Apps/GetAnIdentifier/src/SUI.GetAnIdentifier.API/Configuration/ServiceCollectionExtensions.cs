using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SUI.GetAnIdentifier.Infrastructure;

namespace SUI.GetAnIdentifier.API.Configuration;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection LoadSettings(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<AuthSettings>()
            .Bind(configuration.GetSection(AuthSettings.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<AuthTokenServiceConfig>()
            .Bind(configuration.GetSection(AuthTokenServiceConfig.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }

    public static IServiceCollection LoadSecretsFromSettings(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<JwtSecrets>()
            .Bind(configuration.GetSection(JwtSecrets.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services
            .AddOptions<PdsSecrets>()
            .Bind(configuration.GetSection(PdsSecrets.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Register the custom PEM validator
        services.AddSingleton<IValidateOptions<PdsSecrets>, PdsSecretsValidator>();

        return services;
    }

    public static IServiceCollection LoadSecretsFromKeyVault(
        this IServiceCollection services,
        IConfigurationManager configuration,
        string vaultUriValue
    )
    {
        if (
            !Uri.TryCreate(vaultUriValue, UriKind.Absolute, out var vaultUri)
            || vaultUri.Scheme != Uri.UriSchemeHttps
        )
            throw new InvalidOperationException(
                "KeyVault:VaultUri must be an absolute https:// URI."
            );

        configuration.AddAzureKeyVault(
            vaultUri,
            new DefaultAzureCredential(),
            new GetAnIdKeyVaultSecretManager()
        );

        return services;
    }
}
