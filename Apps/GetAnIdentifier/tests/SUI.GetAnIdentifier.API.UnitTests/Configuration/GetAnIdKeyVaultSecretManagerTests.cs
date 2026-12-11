using Azure.Security.KeyVault.Secrets;
using SUI.GetAnIdentifier.API.Configuration;
using SUI.GetAnIdentifier.Infrastructure;

namespace SUI.GetAnIdentifier.API.UnitTests.Configuration;

public class GetAnIdKeyVaultSecretManagerTests
{
    private readonly GetAnIdKeyVaultSecretManager _sut = new();

    public static TheoryData<string, string> GetKeyData =>
        new()
        {
            { "nhs-digital-private-key", $"{PdsSecrets.SectionName}:NHS_DIGITAL_PRIVATE_KEY" },
            { "nhs-digital-kid", $"{PdsSecrets.SectionName}:NHS_DIGITAL_KID" },
            { "nhs-digital-client-id", $"{PdsSecrets.SectionName}:NHS_DIGITAL_CLIENT_ID" },
            { "auth-settings-issuer", $"{JwtSecrets.SectionName}:Issuer" },
            { "auth-settings-audience", $"{JwtSecrets.SectionName}:Audience" },
        };

    public static TheoryData<string, bool> LoadData =>
        new()
        {
            { "nhs-digital-private-key", true },
            { "nhs-digital-kid", true },
            { "nhs-digital-client-id", true },
            { "auth-settings-issuer", true },
            { "auth-settings-audience", true },
            { "nhs-digital-other", false },
            { "auth-settings-other", false },
        };

    [Theory]
    [MemberData(nameof(LoadData))]
    public void Load_CorrectlyReturnsPresenceOfSecretInVault(string secret, bool expectedResult)
    {
        var secretProperties = new SecretProperties(secret);
        var result = _sut.Load(secretProperties);

        Assert.Equal(expectedResult, result);
    }

    [Fact]
    public void Load_ThrowsErrorIfNull()
    {
        Assert.Throws<ArgumentNullException>(() => _sut.Load(null));
    }

    [Theory]
    [MemberData(nameof(GetKeyData))]
    public void GetKey_CorrectlyReturnsSecret(string secret, string expectedKey)
    {
        var secretProperties = new KeyVaultSecret(secret, "");
        var key = _sut.GetKey(secretProperties);

        Assert.Equal(expectedKey, key);
    }

    [Fact]
    public void GetKey_ThrowsErrorIfNull()
    {
        Assert.Throws<ArgumentNullException>(() => _sut.GetKey(null));
    }
}
