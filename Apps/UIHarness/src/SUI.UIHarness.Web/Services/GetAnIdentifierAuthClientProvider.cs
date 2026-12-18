using System.Text.Json;
using SUI.UIHarness.Web.Models;

namespace SUI.UIHarness.Web.Services;

public class GetAnIdentifierAuthClientProvider : IGetAnIdentifierAuthClientProvider
{
    private readonly Lazy<IReadOnlyList<AuthClient>> _authClients;
    private readonly IConfiguration _configuration;

    public GetAnIdentifierAuthClientProvider(IConfiguration configuration)
    {
        _configuration = configuration;
        _authClients = new Lazy<IReadOnlyList<AuthClient>>(Load);
    }

    public IReadOnlyList<AuthClient> GetAuthClients() => _authClients.Value;

    private AuthClient[] Load()
    {
        var section = _configuration.GetSection("AuthClientCredentials");

        if (!string.IsNullOrWhiteSpace(section.Value))
        {
            var credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(section.Value)
                ?? throw new InvalidOperationException("AuthClientCredentials could not be deserialised as a JSON map.");

            return credentials
                .Where(kvp => !string.IsNullOrWhiteSpace(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
                .Select(kvp => new AuthClient(kvp.Key, kvp.Value, kvp.Key, true))
                .ToArray();
        }

        return section.GetChildren()
            .Where(c => !string.IsNullOrWhiteSpace(c.Value))
            .Select(c => new AuthClient(c.Key, c.Value!, c.Key, true))
            .ToArray();
    }
}
