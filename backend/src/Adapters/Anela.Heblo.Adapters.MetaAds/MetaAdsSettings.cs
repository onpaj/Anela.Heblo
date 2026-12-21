using Anela.Heblo.Application.Features.MarketingAds.Contracts;

namespace Anela.Heblo.Adapters.MetaAds;

public class MetaAdsSettings
{
    public const string ConfigurationKey = "MetaAds";

    /// <summary>Ad account ID in the form "act_123456789".</summary>
    public string AccountId { get; set; } = string.Empty;

    /// <summary>System User token from Meta Business Manager. Store in secrets.json / Key Vault.</summary>
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>Graph API version, e.g. "v21.0".</summary>
    public string ApiVersion { get; set; } = "v21.0";

    /// <summary>
    /// True when the settings required to call Meta are real values (not blank, not an
    /// appsettings.json placeholder such as "act_XXXXXXXXX"). See <see cref="AdSettingsGuard"/>.
    /// </summary>
    public bool IsConfigured() => AdSettingsGuard.IsConfigured(AccountId, AccessToken);
}
