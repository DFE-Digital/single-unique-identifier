using SUI.NotificationService.Application.Interfaces;

namespace SUI.NotificationService.EndToEndTests.Stubs;

public sealed class InMemoryWebhookSecretClient(
    IReadOnlyDictionary<string, string> secretsByReference
) : IWebhookSecretClient
{
    public Task<string> GetSecretBase64Async(
        string keyVaultReference,
        CancellationToken cancellationToken = default
    )
    {
        if (secretsByReference.TryGetValue(keyVaultReference, out var secretBase64))
        {
            return Task.FromResult(secretBase64);
        }

        throw new KeyNotFoundException(
            $"No test webhook secret configured for Key Vault reference '{keyVaultReference}'."
        );
    }
}
