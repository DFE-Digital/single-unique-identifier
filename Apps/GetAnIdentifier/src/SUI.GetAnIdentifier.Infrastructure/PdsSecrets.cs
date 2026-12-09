using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

namespace SUI.GetAnIdentifier.Infrastructure;

[ExcludeFromCodeCoverage]
public class PdsSecrets
{
    public static string SectionName => nameof(PdsSecrets);

    [Required(ErrorMessage = "NHS Digital Client ID is required")]
    public required string NHS_DIGITAL_CLIENT_ID { get; init; }

    [Required(ErrorMessage = "NHS Digital Key ID (KID) is required")]
    public required string NHS_DIGITAL_KID { get; init; }

    [Required(ErrorMessage = "NHS Digital Private Key is required")]
    public required string NHS_DIGITAL_PRIVATE_KEY { get; init; }
}
