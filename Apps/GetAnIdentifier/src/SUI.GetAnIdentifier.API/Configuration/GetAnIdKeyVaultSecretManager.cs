using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;
using SUI.GetAnIdentifier.Infrastructure;

namespace SUI.GetAnIdentifier.API.Configuration;

internal sealed class GetAnIdKeyVaultSecretManager : KeyVaultSecretManager
{
    private static readonly Dictionary<string, string> SecretMap = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["nhs-digital-private-key"] = $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY",
        ["nhs-digital-kid"] = $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID",
        ["nhs-digital-client-id"] = $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID",
        ["auth-settings-issuer"] = $"{JwtSecrets.SectionName}:Issuer",
        ["auth-settings-audience"] = $"{JwtSecrets.SectionName}:Audience",
    };

    public override bool Load(SecretProperties secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return SecretMap.ContainsKey(secret.Name);
    }

    public override string GetKey(KeyVaultSecret secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        return SecretMap.TryGetValue(secret.Name, out var key) ? key : base.GetKey(secret);
    }
}
