using MudBlazor;

namespace SlimCAB.Web.Components.Theme;

/// <summary>
/// Defines the Industrial Blue dark color palette, surface hierarchy, and typography for SlimCAB.
/// </summary>
public static class SlimCabTheme
{
    public static MudTheme DarkTheme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Background = "#1B1F23",
            Surface = "#242A30",
            BackgroundGray = "#2E3740",
            DrawerBackground = "#15181C",
            DrawerText = "#DCDCDD",
            DrawerIcon = "#C5C3C6",
            AppbarBackground = "#15181C",
            AppbarText = "#DCDCDD",
            LinesDefault = "#46494C",
            LinesInputs = "#46494C",
            Divider = "#46494C",
            TableLines = "#46494C",
            TextPrimary = "#DCDCDD",
            TextSecondary = "#C5C3C6",
            TextDisabled = "#8A929A",
            Primary = "#1985A1",
            PrimaryDarken = "#136A82",
            PrimaryLighten = "#25A3C4",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#4C5C68",
            SecondaryContrastText = "#DCDCDD",
            Info = "#5B93A6",
            Success = "#4E9A74",
            Warning = "#C7923E",
            Error = "#C85A5A",
            ActionDefault = "#C5C3C6",
            ActionDisabled = "#6D737A",
            OverlayDark = "rgba(15, 18, 22, 0.78)"
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "6px",
            DrawerWidthLeft = "240px",
            AppbarHeight = "56px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Inter", "Segoe UI", "system-ui", "-apple-system", "sans-serif"],
                FontSize = "0.875rem"
            },
            H4 = new H4Typography { FontWeight = "600", FontSize = "1.5rem" },
            H5 = new H5Typography { FontWeight = "600", FontSize = "1.25rem" },
            H6 = new H6Typography { FontWeight = "600", FontSize = "1.05rem" }
        }
    };
}
