using System.ComponentModel.DataAnnotations;

namespace SUI.GetAnIdentifier.API.Configuration;

public class JwtSecrets
{
    public const string SectionName = nameof(JwtSecrets);

    [Required(ErrorMessage = "OIDC Issuer is required")]
    [AbsoluteHttpsUri(ErrorMessage = "OIDC Issuer must be an absolute HTTPS URI")]
    public required string Issuer { get; set; }

    [Required(ErrorMessage = "OIDC Audience is required")]
    public required string Audience { get; set; }
}
