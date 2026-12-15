namespace SlimCAB.Application.Common;

/// <summary>
/// Controls UI branding settings configurable via appsettings.
/// </summary>
public sealed class BrandingOptions
{
    public const string SectionName = "Branding";

    public string AppTitle { get; set; } = "SlimCAB";

    public string EffectiveAppTitle =>
        string.IsNullOrWhiteSpace(AppTitle) ? "SlimCAB" : AppTitle.Trim();
}
