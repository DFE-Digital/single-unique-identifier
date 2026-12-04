using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SUI.NotificationService.Application.Interfaces;
using SUI.NotificationService.Infrastructure.Repositories;

namespace SUI.NotificationService.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Provides the composition point for infrastructure shared by the Notification Service
    /// modules. Concrete registrations are intentionally deferred until they are required.
    /// </summary>
    public static IServiceCollection AddNotificationServiceInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        TokenCredential? credential = null
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<TokenCredential>(_ => credential ?? new DefaultAzureCredential());

        var keyVaultUriValue = configuration["KeyVault:VaultUri"];
        if (!string.IsNullOrWhiteSpace(keyVaultUriValue))
        {
            if (
                !Uri.TryCreate(keyVaultUriValue, UriKind.Absolute, out var keyVaultUri)
                || keyVaultUri.Scheme != Uri.UriSchemeHttps
            )
            {
                throw new InvalidOperationException(
                    "KeyVault:VaultUri must be an absolute https:// URI."
                );
            }

            services.TryAddSingleton(serviceProvider => new SecretClient(
                keyVaultUri,
                serviceProvider.GetRequiredService<TokenCredential>()
            ));
        }

        services.AddSingleton(serviceProvider =>
        {
            var serviceUri = configuration["TableStorage:ServiceUri"];
            if (Uri.TryCreate(serviceUri, UriKind.Absolute, out var tableServiceUri))
            {
                return new TableServiceClient(
                    tableServiceUri,
                    serviceProvider.GetRequiredService<TokenCredential>()
                );
            }

            var connectionString = configuration.GetConnectionString("TableStorage");
            if (
                string.Equals(
                    connectionString,
                    "UseDevelopmentStorage=true",
                    StringComparison.Ordinal
                )
            )
            {
                return new TableServiceClient(connectionString);
            }

            throw new InvalidOperationException(
                "TableStorage:ServiceUri must be configured. "
                    + "UseDevelopmentStorage=true is supported only for local Azurite development."
            );
        });

        // Register the Repositories, passing in the ServiceClient so they can request their own table names
        services.AddSingleton<ISupplierWebhookRepository>(provider =>
        {
            var tableName = GetRequiredTableName(
                configuration,
                "TableStorage:SupplierWebhooksTableName"
            );

            return new SupplierWebhookRepository(
                provider.GetRequiredService<TableServiceClient>().GetTableClient(tableName),
                provider.GetRequiredService<ILogger<SupplierWebhookRepository>>()
            );
        });

        services.AddSingleton<IWebhookReceiptRepository>(provider =>
        {
            var tableName = GetRequiredTableName(
                configuration,
                "TableStorage:WebhookReceiptsTableName"
            );

            return new WebhookReceiptRepository(
                provider.GetRequiredService<TableServiceClient>().GetTableClient(tableName),
                provider.GetRequiredService<ILogger<WebhookReceiptRepository>>()
            );
        });

        services.AddSingleton<IWebhookDeliveryAttemptRepository>(provider =>
        {
            var tableName = GetRequiredTableName(
                configuration,
                "TableStorage:WebhookDeliveryAttemptsTableName"
            );

            return new WebhookDeliveryAttemptRepository(
                provider.GetRequiredService<TableServiceClient>().GetTableClient(tableName),
                provider.GetRequiredService<ILogger<WebhookDeliveryAttemptRepository>>()
            );
        });

        return services;
    }

    private static string GetRequiredTableName(IConfiguration configuration, string key)
    {
        var configured = configuration[key];
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException($"{key} must be configured.");
        }

        return configured.Trim();
    }
}
