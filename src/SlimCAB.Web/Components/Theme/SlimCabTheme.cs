using MudBlazor;

namespace SlimCAB.Web.Components.Theme;

/// <summary>
/// Defines the high-contrast dark color palette and typography for SlimCAB.
/// </summary>
public static class SlimCabTheme
{
    public static MudTheme DarkTheme { get; } = new()
    {
        PaletteDark = new PaletteDark
        {
            Background = "#0F141B",
            Surface = "#161D26",
            BackgroundGray = "#1E2733",
            DrawerBackground = "#121820",
            DrawerText = "#E6EDF5",
            DrawerIcon = "#9FB0C3",
            AppbarBackground = "#121820",
            AppbarText = "#E6EDF5",
            LinesDefault = "#283342",
            LinesInputs = "#283342",
            Divider = "#283342",
            TableLines = "#283342",
            TextPrimary = "#E6EDF5",
            TextSecondary = "#9FB0C3",
            TextDisabled = "#64748B",
            Primary = "#3B82F6",
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#64748B",
            Info = "#38BDF8",
            Success = "#22C55E",
            Warning = "#F59E0B",
            Error = "#EF4444",
            ActionDefault = "#9FB0C3",
            ActionDisabled = "#475569",
            OverlayDark = "rgba(9, 13, 18, 0.78)"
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
