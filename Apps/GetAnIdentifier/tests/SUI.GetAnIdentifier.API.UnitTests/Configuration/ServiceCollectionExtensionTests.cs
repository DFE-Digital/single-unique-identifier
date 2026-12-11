using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SUI.GetAnIdentifier.API.Configuration;

namespace SUI.GetAnIdentifier.API.UnitTests.Configuration;

public class ServiceCollectionExtensionTests
{
    private readonly IServiceCollection _services = Substitute.For<IServiceCollection>();

    [Theory]
    [InlineData("NotAUri")]
    [InlineData("file://Not//Https//")]
    [InlineData("mailto:not@https.com")]
    public void LoadSecretsFromKeyVault_ThrowsWhenUriIsMalformed(string vaultUri)
    {
        var config = Substitute.For<IConfigurationManager>();
        Assert.Throws<InvalidOperationException>(() =>
            _services.LoadSecretsFromKeyVault(config, vaultUri)
        );
    }

    [Fact]
    public void LoadSecretsFromKeyVault_SucceedsWithValidUri()
    {
        var config = Substitute.For<IConfigurationManager>();
        var vaultUri = new Uri("https://test.vault.azure.net/", UriKind.Absolute);

        _services.LoadSecretsFromKeyVault(config, vaultUri.OriginalString);

        config.Received(1).Add(Arg.Any<AzureKeyVaultConfigurationSource>());
        Assert.NotNull(_services);
    }
}
