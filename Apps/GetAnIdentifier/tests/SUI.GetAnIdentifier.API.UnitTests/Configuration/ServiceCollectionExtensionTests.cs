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
    public void LoadKeyVault_ThrowsWhenUriIsMalformed(string vaultUri)
    {
        var config = Substitute.For<IConfigurationManager>();
        Assert.Throws<InvalidOperationException>(() => _services.LoadKeyVault(config, vaultUri));
    }

    [Fact]
    public void LoadKeyVault_SucceedsWithValidUri()
    {
        var config = Substitute.For<IConfigurationManager>();
        var vaultUri = new Uri("https://test.vault.azure.net/", UriKind.Absolute);

        _services.LoadKeyVault(config, vaultUri.OriginalString);

        config.Received(1).Add(Arg.Any<AzureKeyVaultConfigurationSource>());
        Assert.NotNull(_services);
    }
}
