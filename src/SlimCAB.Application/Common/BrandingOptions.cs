namespace SlimCAB.Application.Common;

/// <summary>
/// Controls UI branding and theme override settings configurable via appsettings.
/// </summary>
public sealed class BrandingOptions
{
    public const string SectionName = "Branding";

    public string AppTitle { get; set; } = "SlimCAB";
    public string CustomCssPath { get; set; } = "data/custom.css";
    public bool ShowAttribution { get; set; } = true;

    public string EffectiveAppTitle =>
        string.IsNullOrWhiteSpace(AppTitle) ? "SlimCAB" : AppTitle.Trim();
}
