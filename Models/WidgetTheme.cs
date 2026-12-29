using System.Windows.Media;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace CliUsageWidget.Models;

public sealed class WidgetTheme
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }

    // Window / DWM chrome
    public bool IsDark { get; init; } = true;
    public bool UseAcrylic { get; init; } = true;
    public required string DwmBorderHex { get; init; }

    // Root surface gradient
    public required string SurfaceTopHex { get; init; }
    public required string SurfaceBottomHex { get; init; }

    // Card, chip, and divider surfaces
    public required string CardBackgroundHex { get; init; }
    public required string CardBorderHex { get; init; }
    public required string ChipBackgroundHex { get; init; }
    public required string ChipBorderHex { get; init; }
    public required string DividerHex { get; init; }
    public required string TrackBackgroundHex { get; init; }

    // Typography
    public required string TitleForegroundHex { get; init; }
    public required string PrimaryTextHex { get; init; }
    public required string SecondaryTextHex { get; init; }
    public required string MutedTextHex { get; init; }

    // Controls (header icons & pills)
    public required string IconForegroundHex { get; init; }
    public required string IconHoverBgHex { get; init; }
    public required string IconPressedBgHex { get; init; }
    public required string IconHoverFgHex { get; init; }

    public required string PillBackgroundHex { get; init; }
    public required string PillBorderHex { get; init; }
    public required string PillForegroundHex { get; init; }
    public required string PillHoverBgHex { get; init; }
    public required string PillPressedBgHex { get; init; }

    // Theme accents & semantic states
    public required string AccentPrimaryHex { get; init; }
    public required string AccentSecondaryHex { get; init; }
    public required string AccentSurfaceHex { get; init; }

    public string WarningBarHex { get; init; } = "#F59E0B";
    public string WarningTextHex { get; init; } = "#FBBF24";
    public string DangerBarHex { get; init; } = "#EF4444";
    public string DangerTextHex { get; init; } = "#F87171";
    public string UnknownBarHex { get; init; } = "#475569";
    public string UnknownTextHex { get; init; } = "#64748B";

    public string ErrorBoxBgHex { get; init; } = "#24EF4444";
    public string ErrorBoxBorderHex { get; init; } = "#44EF4444";
    public string ErrorBoxTextHex { get; init; } = "#FCA5A5";

    // Tooltip
    public required string TooltipBgHex { get; init; }
    public required string TooltipFgHex { get; init; }
    public required string TooltipBorderHex { get; init; }

    // Swatch preview colors for the Settings theme picker
    public required string PreviewBgHex { get; init; }
    public required string PreviewCardHex { get; init; }
    public required string PreviewAccent1Hex { get; init; }
    public required string PreviewAccent2Hex { get; init; }

    public MediaColor ParseColor(string hex) => (MediaColor)MediaColorConverter.ConvertFromString(hex);
    public SolidColorBrush CreateBrush(string hex) => new(ParseColor(hex));

    public System.Windows.Media.Brush CreateSurfaceBrush()
    {
        return new LinearGradientBrush(
            ParseColor(SurfaceTopHex),
            ParseColor(SurfaceBottomHex),
            new System.Windows.Point(0, 0),
            new System.Windows.Point(1, 1));
    }

    public int ToDwmBorderColorRef()
    {
        var c = ParseColor(DwmBorderHex);
        // Win32 COLORREF is 0x00BBGGRR
        return (c.B << 16) | (c.G << 8) | c.R;
    }
}

public static class WidgetThemes
{
    public const string DefaultThemeId = "glass";

    public static IReadOnlyList<WidgetTheme> All { get; } =
    [
        new WidgetTheme
        {
            Id = "glass",
            Name = "Glass",
            Description = "Frosted dark acrylic",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#363C45",
            SurfaceTopHex = "#9611131A",
            SurfaceBottomHex = "#A8151923",
            CardBackgroundHex = "#14FFFFFF",
            CardBorderHex = "#1EFFFFFF",
            ChipBackgroundHex = "#16FFFFFF",
            ChipBorderHex = "#24FFFFFF",
            DividerHex = "#16FFFFFF",
            TrackBackgroundHex = "#22FFFFFF",
            TitleForegroundHex = "#F8FAFC",
            PrimaryTextHex = "#F1F5F9",
            SecondaryTextHex = "#CBD5E1",
            MutedTextHex = "#828CA0",
            IconForegroundHex = "#B4BDD0",
            IconHoverBgHex = "#24FFFFFF",
            IconPressedBgHex = "#36FFFFFF",
            IconHoverFgHex = "#FFFFFFFF",
            PillBackgroundHex = "#18FFFFFF",
            PillBorderHex = "#26FFFFFF",
            PillForegroundHex = "#CBD5E1",
            PillHoverBgHex = "#2AFFFFFF",
            PillPressedBgHex = "#38FFFFFF",
            AccentPrimaryHex = "#60A5FA",
            AccentSecondaryHex = "#34D399",
            AccentSurfaceHex = "#2C60A5FA",
            TooltipBgHex = "#F21A1D27",
            TooltipFgHex = "#F1F5F9",
            TooltipBorderHex = "#33FFFFFF",
            PreviewBgHex = "#181C26",
            PreviewCardHex = "#2A3040",
            PreviewAccent1Hex = "#60A5FA",
            PreviewAccent2Hex = "#34D399"
        },
        new WidgetTheme
        {
            Id = "frost",
            Name = "Frost",
            Description = "Light frosted glass",
            IsDark = false,
            UseAcrylic = true,
            DwmBorderHex = "#CBD5E1",
            SurfaceTopHex = "#62F4F8FF",
            SurfaceBottomHex = "#76E4EDF8",
            CardBackgroundHex = "#4CFFFFFF",
            CardBorderHex = "#260F172A",
            ChipBackgroundHex = "#58FFFFFF",
            ChipBorderHex = "#240F172A",
            DividerHex = "#1F0F172A",
            TrackBackgroundHex = "#1E0F172A",
            TitleForegroundHex = "#0F172A",
            PrimaryTextHex = "#0F172A",
            SecondaryTextHex = "#1E293B",
            MutedTextHex = "#475569",
            IconForegroundHex = "#334155",
            IconHoverBgHex = "#180F172A",
            IconPressedBgHex = "#280F172A",
            IconHoverFgHex = "#0F172A",
            PillBackgroundHex = "#58FFFFFF",
            PillBorderHex = "#280F172A",
            PillForegroundHex = "#0F172A",
            PillHoverBgHex = "#8CFFFFFF",
            PillPressedBgHex = "#240F172A",
            AccentPrimaryHex = "#2563EB",
            AccentSecondaryHex = "#059669",
            AccentSurfaceHex = "#242563EB",
            WarningBarHex = "#D97706",
            WarningTextHex = "#B45309",
            DangerBarHex = "#DC2626",
            DangerTextHex = "#B91C1C",
            UnknownBarHex = "#94A3B8",
            UnknownTextHex = "#64748B",
            ErrorBoxBgHex = "#1EDC2626",
            ErrorBoxBorderHex = "#44DC2626",
            ErrorBoxTextHex = "#991B1B",
            TooltipBgHex = "#F5FFFFFF",
            TooltipFgHex = "#0F172A",
            TooltipBorderHex = "#330F172A",
            PreviewBgHex = "#E9F0FA",
            PreviewCardHex = "#FFFFFF",
            PreviewAccent1Hex = "#2563EB",
            PreviewAccent2Hex = "#059669"
        },
        new WidgetTheme
        {
            Id = "tokyo",
            Name = "Tokyo Night",
            Description = "Indigo storm & neon",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#414868",
            SurfaceTopHex = "#EA1A1B26",
            SurfaceBottomHex = "#F216161E",
            CardBackgroundHex = "#CC24283B",
            CardBorderHex = "#4A567C",
            ChipBackgroundHex = "#CC24283B",
            ChipBorderHex = "#414868",
            DividerHex = "#3B4261",
            TrackBackgroundHex = "#2F3549",
            TitleForegroundHex = "#C0CAF5",
            PrimaryTextHex = "#C0CAF5",
            SecondaryTextHex = "#A9B1D6",
            MutedTextHex = "#737AA2",
            IconForegroundHex = "#9AA5CE",
            IconHoverBgHex = "#2E7AA2F7",
            IconPressedBgHex = "#447AA2F7",
            IconHoverFgHex = "#C0CAF5",
            PillBackgroundHex = "#267AA2F7",
            PillBorderHex = "#4D7AA2F7",
            PillForegroundHex = "#C0CAF5",
            PillHoverBgHex = "#3D7AA2F7",
            PillPressedBgHex = "#557AA2F7",
            AccentPrimaryHex = "#7AA2F7",
            AccentSecondaryHex = "#BB9AF7",
            AccentSurfaceHex = "#337AA2F7",
            WarningBarHex = "#E0AF68",
            WarningTextHex = "#E0AF68",
            DangerBarHex = "#F7768E",
            DangerTextHex = "#F7768E",
            TooltipBgHex = "#F51A1B26",
            TooltipFgHex = "#C0CAF5",
            TooltipBorderHex = "#414868",
            PreviewBgHex = "#1A1B26",
            PreviewCardHex = "#24283B",
            PreviewAccent1Hex = "#7AA2F7",
            PreviewAccent2Hex = "#BB9AF7"
        },
        new WidgetTheme
        {
            Id = "cyberpunk",
            Name = "Cyberpunk",
            Description = "Synthwave neon grid",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#FF2A85",
            SurfaceTopHex = "#ED0E0717",
            SurfaceBottomHex = "#F4170B28",
            CardBackgroundHex = "#BB1B102E",
            CardBorderHex = "#66FF2A85",
            ChipBackgroundHex = "#CC1E1233",
            ChipBorderHex = "#5500F0FF",
            DividerHex = "#38FF2A85",
            TrackBackgroundHex = "#302348",
            TitleForegroundHex = "#00F0FF",
            PrimaryTextHex = "#FDF2FF",
            SecondaryTextHex = "#E2C6F5",
            MutedTextHex = "#9B7AB8",
            IconForegroundHex = "#D98EFF",
            IconHoverBgHex = "#30FF2A85",
            IconPressedBgHex = "#48FF2A85",
            IconHoverFgHex = "#00F0FF",
            PillBackgroundHex = "#28FF2A85",
            PillBorderHex = "#77FF2A85",
            PillForegroundHex = "#FFE4F2",
            PillHoverBgHex = "#44FF2A85",
            PillPressedBgHex = "#5EFF2A85",
            AccentPrimaryHex = "#00F0FF",
            AccentSecondaryHex = "#FF2A85",
            AccentSurfaceHex = "#3000F0FF",
            WarningBarHex = "#FCEE0A",
            WarningTextHex = "#FCEE0A",
            DangerBarHex = "#FF2A85",
            DangerTextHex = "#FF5CA8",
            ErrorBoxBgHex = "#2EFF2A85",
            ErrorBoxBorderHex = "#77FF2A85",
            ErrorBoxTextHex = "#FF99C8",
            TooltipBgHex = "#F5120820",
            TooltipFgHex = "#FDF2FF",
            TooltipBorderHex = "#88FF2A85",
            PreviewBgHex = "#0E0717",
            PreviewCardHex = "#1E1133",
            PreviewAccent1Hex = "#00F0FF",
            PreviewAccent2Hex = "#FF2A85"
        },
        new WidgetTheme
        {
            Id = "forest",
            Name = "Forest",
            Description = "Deep pine & moss",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#2F5442",
            SurfaceTopHex = "#E80E1B15",
            SurfaceBottomHex = "#F20A1410",
            CardBackgroundHex = "#B8162820",
            CardBorderHex = "#4434D399",
            ChipBackgroundHex = "#C4182B22",
            ChipBorderHex = "#3C34D399",
            DividerHex = "#2834D399",
            TrackBackgroundHex = "#243B30",
            TitleForegroundHex = "#ECFDF5",
            PrimaryTextHex = "#E2F7EC",
            SecondaryTextHex = "#B8DEC9",
            MutedTextHex = "#77A38C",
            IconForegroundHex = "#95C4AB",
            IconHoverBgHex = "#2834D399",
            IconPressedBgHex = "#4034D399",
            IconHoverFgHex = "#ECFDF5",
            PillBackgroundHex = "#2234D399",
            PillBorderHex = "#4434D399",
            PillForegroundHex = "#D1FAE5",
            PillHoverBgHex = "#3634D399",
            PillPressedBgHex = "#4E34D399",
            AccentPrimaryHex = "#34D399",
            AccentSecondaryHex = "#A3E635",
            AccentSurfaceHex = "#2D34D399",
            WarningBarHex = "#FBBF24",
            WarningTextHex = "#FCD34D",
            DangerBarHex = "#F87171",
            DangerTextHex = "#FCA5A5",
            TooltipBgHex = "#F50D1A14",
            TooltipFgHex = "#ECFDF5",
            TooltipBorderHex = "#4434D399",
            PreviewBgHex = "#0E1B15",
            PreviewCardHex = "#172B21",
            PreviewAccent1Hex = "#34D399",
            PreviewAccent2Hex = "#A3E635"
        },
        new WidgetTheme
        {
            Id = "ocean",
            Name = "Ocean",
            Description = "Abyssal teal & aqua",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#1E5570",
            SurfaceTopHex = "#E4081A28",
            SurfaceBottomHex = "#F005121E",
            CardBackgroundHex = "#B50F293D",
            CardBorderHex = "#4438BDF8",
            ChipBackgroundHex = "#C4112E44",
            ChipBorderHex = "#3C38BDF8",
            DividerHex = "#2638BDF8",
            TrackBackgroundHex = "#1B3B52",
            TitleForegroundHex = "#F0F9FF",
            PrimaryTextHex = "#E0F2FE",
            SecondaryTextHex = "#BAE6FD",
            MutedTextHex = "#6EA4BF",
            IconForegroundHex = "#8DC7E3",
            IconHoverBgHex = "#2838BDF8",
            IconPressedBgHex = "#4038BDF8",
            IconHoverFgHex = "#F0F9FF",
            PillBackgroundHex = "#2238BDF8",
            PillBorderHex = "#4838BDF8",
            PillForegroundHex = "#E0F2FE",
            PillHoverBgHex = "#3638BDF8",
            PillPressedBgHex = "#4E38BDF8",
            AccentPrimaryHex = "#38BDF8",
            AccentSecondaryHex = "#2DD4BF",
            AccentSurfaceHex = "#2E38BDF8",
            TooltipBgHex = "#F5081A28",
            TooltipFgHex = "#F0F9FF",
            TooltipBorderHex = "#4438BDF8",
            PreviewBgHex = "#081A28",
            PreviewCardHex = "#102C40",
            PreviewAccent1Hex = "#38BDF8",
            PreviewAccent2Hex = "#2DD4BF"
        },
        new WidgetTheme
        {
            Id = "sunset",
            Name = "Sunset",
            Description = "Warm dusk & coral",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#6B384A",
            SurfaceTopHex = "#EA201321",
            SurfaceBottomHex = "#F22A161E",
            CardBackgroundHex = "#BC341D2A",
            CardBorderHex = "#44FB923C",
            ChipBackgroundHex = "#C438202D",
            ChipBorderHex = "#3CFB923C",
            DividerHex = "#28FB923C",
            TrackBackgroundHex = "#472736",
            TitleForegroundHex = "#FFF7ED",
            PrimaryTextHex = "#FFEDD5",
            SecondaryTextHex = "#F7C9B6",
            MutedTextHex = "#B3848F",
            IconForegroundHex = "#DBA8A8",
            IconHoverBgHex = "#28FB923C",
            IconPressedBgHex = "#42FB923C",
            IconHoverFgHex = "#FFF7ED",
            PillBackgroundHex = "#24FB923C",
            PillBorderHex = "#48FB923C",
            PillForegroundHex = "#FFEDD5",
            PillHoverBgHex = "#38FB923C",
            PillPressedBgHex = "#4EFB923C",
            AccentPrimaryHex = "#FB923C",
            AccentSecondaryHex = "#F472B6",
            AccentSurfaceHex = "#30FB923C",
            TooltipBgHex = "#F5221321",
            TooltipFgHex = "#FFF7ED",
            TooltipBorderHex = "#48FB923C",
            PreviewBgHex = "#201321",
            PreviewCardHex = "#361E2B",
            PreviewAccent1Hex = "#FB923C",
            PreviewAccent2Hex = "#F472B6"
        },
        new WidgetTheme
        {
            Id = "nord",
            Name = "Nord",
            Description = "Arctic polar night",
            IsDark = true,
            UseAcrylic = true,
            DwmBorderHex = "#4C566A",
            SurfaceTopHex = "#EC2E3440",
            SurfaceBottomHex = "#F4242933",
            CardBackgroundHex = "#CC3B4252",
            CardBorderHex = "#4C566A",
            ChipBackgroundHex = "#CC3B4252",
            ChipBorderHex = "#4C566A",
            DividerHex = "#434C5E",
            TrackBackgroundHex = "#434C5E",
            TitleForegroundHex = "#ECEFF4",
            PrimaryTextHex = "#E5E9F0",
            SecondaryTextHex = "#D8DEE9",
            MutedTextHex = "#8C98AD",
            IconForegroundHex = "#B4BFCE",
            IconHoverBgHex = "#2C88C0D0",
            IconPressedBgHex = "#4488C0D0",
            IconHoverFgHex = "#ECEFF4",
            PillBackgroundHex = "#2688C0D0",
            PillBorderHex = "#4888C0D0",
            PillForegroundHex = "#ECEFF4",
            PillHoverBgHex = "#3A88C0D0",
            PillPressedBgHex = "#5088C0D0",
            AccentPrimaryHex = "#88C0D0",
            AccentSecondaryHex = "#A3BE8C",
            AccentSurfaceHex = "#3088C0D0",
            WarningBarHex = "#EBCB8B",
            WarningTextHex = "#EBCB8B",
            DangerBarHex = "#BF616A",
            DangerTextHex = "#D08770",
            TooltipBgHex = "#F52E3440",
            TooltipFgHex = "#ECEFF4",
            TooltipBorderHex = "#4C566A",
            PreviewBgHex = "#2E3440",
            PreviewCardHex = "#3B4252",
            PreviewAccent1Hex = "#88C0D0",
            PreviewAccent2Hex = "#A3BE8C"
        }
    ];

    public static WidgetTheme GetById(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var match = All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return All[0];
    }
}
