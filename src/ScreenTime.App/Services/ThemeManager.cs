using System.Windows;
using SkiaSharp;

namespace ScreenTime.App.Services;

public sealed record ThemeDefinition(
    string Key,
    string DisplayName,
    string Description,
    bool IsDark,
    int CaptionColorRef,
    string PreviewCanvasHex,
    string PreviewCardHex,
    string PreviewAccentHex,
    string PreviewSecondaryHex,
    string PreviewTextHex,
    SKColor ChartPrimary,
    SKColor ChartSecondary,
    SKColor ChartActive,
    SKColor ChartIdle,
    SKColor ChartLabel,
    SKColor ChartGrid,
    SKColor ChartLegend,
    SKColor ChartTooltipBg,
    SKColor ChartTooltipText,
    SKColor ChartCardBg);

public static class ThemeManager
{
    public static IReadOnlyList<ThemeDefinition> AvailableThemes { get; } =
    [
        new(
            Key: "Dark",
            DisplayName: "Midnight",
            Description: "Deep navy dark",
            IsDark: true,
            CaptionColorRef: 0x001B100B,
            PreviewCanvasHex: "#0B101B",
            PreviewCardHex: "#151E2F",
            PreviewAccentHex: "#6366F1",
            PreviewSecondaryHex: "#38BDF8",
            PreviewTextHex: "#F1F5F9",
            ChartPrimary: new(99, 102, 241),
            ChartSecondary: new(56, 189, 248),
            ChartActive: new(16, 185, 129),
            ChartIdle: new(245, 158, 11, 195),
            ChartLabel: new(148, 163, 184),
            ChartGrid: new(35, 48, 74),
            ChartLegend: new(226, 232, 240),
            ChartTooltipBg: new(15, 23, 42, 242),
            ChartTooltipText: new(241, 245, 249),
            ChartCardBg: new(21, 30, 47)),

        new(
            Key: "Light",
            DisplayName: "Daylight",
            Description: "Clean cool light",
            IsDark: false,
            CaptionColorRef: 0x00F9F5F1,
            PreviewCanvasHex: "#F1F5F9",
            PreviewCardHex: "#FFFFFF",
            PreviewAccentHex: "#4F46E5",
            PreviewSecondaryHex: "#0284C7",
            PreviewTextHex: "#0F172A",
            ChartPrimary: new(79, 70, 229),
            ChartSecondary: new(2, 132, 199),
            ChartActive: new(5, 150, 105),
            ChartIdle: new(217, 119, 6, 195),
            ChartLabel: new(71, 85, 105),
            ChartGrid: new(226, 232, 240),
            ChartLegend: new(51, 65, 85),
            ChartTooltipBg: new(255, 255, 255, 245),
            ChartTooltipText: new(15, 23, 42),
            ChartCardBg: new(255, 255, 255)),

        new(
            Key: "Nord",
            DisplayName: "Nord",
            Description: "Arctic slate blue",
            IsDark: true,
            CaptionColorRef: 0x00332924,
            PreviewCanvasHex: "#242933",
            PreviewCardHex: "#323947",
            PreviewAccentHex: "#81A1C1",
            PreviewSecondaryHex: "#88C0D0",
            PreviewTextHex: "#ECEFF4",
            ChartPrimary: new(129, 161, 193),
            ChartSecondary: new(136, 192, 208),
            ChartActive: new(163, 190, 140),
            ChartIdle: new(235, 203, 139, 200),
            ChartLabel: new(184, 194, 210),
            ChartGrid: new(67, 76, 94),
            ChartLegend: new(236, 239, 244),
            ChartTooltipBg: new(46, 52, 64, 245),
            ChartTooltipText: new(236, 239, 244),
            ChartCardBg: new(50, 57, 71)),

        new(
            Key: "Forest",
            DisplayName: "Forest",
            Description: "Deep pine dark",
            IsDark: true,
            CaptionColorRef: 0x0010140B,
            PreviewCanvasHex: "#0B1410",
            PreviewCardHex: "#15241D",
            PreviewAccentHex: "#10B981",
            PreviewSecondaryHex: "#34D399",
            PreviewTextHex: "#ECFDF5",
            ChartPrimary: new(16, 185, 129),
            ChartSecondary: new(52, 211, 153),
            ChartActive: new(45, 212, 191),
            ChartIdle: new(251, 191, 36, 195),
            ChartLabel: new(167, 196, 181),
            ChartGrid: new(34, 56, 46),
            ChartLegend: new(236, 253, 245),
            ChartTooltipBg: new(16, 27, 22, 245),
            ChartTooltipText: new(236, 253, 245),
            ChartCardBg: new(21, 36, 29)),

        new(
            Key: "Espresso",
            DisplayName: "Espresso",
            Description: "Warm low-blue dark",
            IsDark: true,
            CaptionColorRef: 0x000F1114,
            PreviewCanvasHex: "#14110F",
            PreviewCardHex: "#221D1A",
            PreviewAccentHex: "#EA580C",
            PreviewSecondaryHex: "#F59E0B",
            PreviewTextHex: "#FAF6F2",
            ChartPrimary: new(234, 88, 12),
            ChartSecondary: new(245, 158, 11),
            ChartActive: new(52, 211, 153),
            ChartIdle: new(251, 191, 36, 190),
            ChartLabel: new(199, 188, 179),
            ChartGrid: new(53, 45, 40),
            ChartLegend: new(250, 246, 242),
            ChartTooltipBg: new(27, 23, 20, 245),
            ChartTooltipText: new(250, 246, 242),
            ChartCardBg: new(34, 29, 26)),

        new(
            Key: "Paper",
            DisplayName: "Paper",
            Description: "Warm sand light",
            IsDark: false,
            CaptionColorRef: 0x00E6EFF3,
            PreviewCanvasHex: "#F3EFE6",
            PreviewCardHex: "#FDFCF9",
            PreviewAccentHex: "#B45309",
            PreviewSecondaryHex: "#0F766E",
            PreviewTextHex: "#1F1B16",
            ChartPrimary: new(180, 83, 9),
            ChartSecondary: new(15, 118, 110),
            ChartActive: new(21, 128, 61),
            ChartIdle: new(217, 119, 6, 195),
            ChartLabel: new(87, 78, 68),
            ChartGrid: new(228, 221, 208),
            ChartLegend: new(31, 27, 22),
            ChartTooltipBg: new(253, 252, 249, 245),
            ChartTooltipText: new(31, 27, 22),
            ChartCardBg: new(253, 252, 249))
    ];

    public static ThemeDefinition Current { get; private set; } = AvailableThemes[0];
    public static string CurrentTheme => Current.Key;
    public static bool IsDark => Current.IsDark;

    public static ThemeDefinition Resolve(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            foreach (var t in AvailableThemes)
            {
                if (string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
        }
        return AvailableThemes[0];
    }

    public static void ApplyTheme(string? themeKey)
    {
        var theme = Resolve(themeKey);
        Current = theme;

        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var dicts = app.Resources.MergedDictionaries;
        for (var i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source?.OriginalString ?? string.Empty;
            if (src.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                dicts.RemoveAt(i);
            }
        }

        var uri = new Uri($"pack://application:,,,/ScreenTime;component/Themes/{theme.Key}Theme.xaml", UriKind.Absolute);
        dicts.Insert(0, new ResourceDictionary { Source = uri });

        foreach (Window win in app.Windows)
        {
            WindowChromeHelper.ApplyTitleBarTheme(win, theme);
        }
    }
}
