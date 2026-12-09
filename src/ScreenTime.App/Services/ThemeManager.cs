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
    string StatusGoodHex,
    string StatusWarnHex,
    string StatusDangerHex,
    string StatusMutedHex,
    SKColor ChartPrimary,
    SKColor ChartSecondary,
    SKColor ChartActive,
    SKColor ChartIdle,
    SKColor ChartLabel,
    SKColor ChartGrid,
    SKColor ChartLegend,
    SKColor ChartTooltipBg,
    SKColor ChartTooltipText,
    SKColor ChartCardBg,
    SKColor[] SeriesColors,
    string[] SeriesHex);

public static class ThemeManager
{
    public static IReadOnlyList<ThemeDefinition> AvailableThemes { get; } =
    [
        new(
            Key: "Light",
            DisplayName: "Daylight",
            Description: "Warm neutral light",
            IsDark: false,
            CaptionColorRef: 0x00EBEFEF,
            PreviewCanvasHex: "#F6F6F3",
            PreviewCardHex: "#FFFFFF",
            PreviewAccentHex: "#1D4ED8",
            PreviewSecondaryHex: "#61615B",
            PreviewTextHex: "#141413",
            StatusGoodHex: "#15803D",
            StatusWarnHex: "#B45309",
            StatusDangerHex: "#B91C1C",
            StatusMutedHex: "#61615B",
            ChartPrimary: new(29, 78, 216),
            ChartSecondary: new(29, 78, 216),
            ChartActive: new(29, 78, 216),
            ChartIdle: new(196, 196, 188),
            ChartLabel: new(97, 97, 91),
            ChartGrid: new(226, 226, 220),
            ChartLegend: new(20, 20, 19),
            ChartTooltipBg: new(255, 255, 255),
            ChartTooltipText: new(20, 20, 19),
            ChartCardBg: new(255, 255, 255),
            SeriesColors:
            [
                new(29, 78, 216), new(15, 118, 110), new(21, 128, 61),
                new(180, 83, 9), new(185, 28, 28), new(71, 85, 105), new(148, 148, 140)
            ],
            SeriesHex: ["#1D4ED8", "#0F766E", "#15803D", "#B45309", "#B91C1C", "#475569", "#94948C"]),

        new(
            Key: "Dark",
            DisplayName: "Charcoal",
            Description: "Matte neutral dark",
            IsDark: true,
            CaptionColorRef: 0x001A1716,
            PreviewCanvasHex: "#111214",
            PreviewCardHex: "#1B1D21",
            PreviewAccentHex: "#2563EB",
            PreviewSecondaryHex: "#9499A6",
            PreviewTextHex: "#F4F4F5",
            StatusGoodHex: "#22C55E",
            StatusWarnHex: "#F59E0B",
            StatusDangerHex: "#F87171",
            StatusMutedHex: "#9499A6",
            ChartPrimary: new(59, 130, 246),
            ChartSecondary: new(96, 165, 250),
            ChartActive: new(59, 130, 246),
            ChartIdle: new(74, 79, 92),
            ChartLabel: new(148, 153, 166),
            ChartGrid: new(43, 46, 54),
            ChartLegend: new(244, 244, 245),
            ChartTooltipBg: new(34, 37, 43),
            ChartTooltipText: new(244, 244, 245),
            ChartCardBg: new(27, 29, 33),
            SeriesColors:
            [
                new(59, 130, 246), new(20, 184, 166), new(34, 197, 94),
                new(245, 158, 11), new(248, 113, 113), new(148, 163, 184), new(100, 105, 118)
            ],
            SeriesHex: ["#3B82F6", "#14B8A6", "#22C55E", "#F59E0B", "#F87171", "#94A3B8", "#646976"]),

        new(
            Key: "Paper",
            DisplayName: "Paper",
            Description: "Warm sand light",
            IsDark: false,
            CaptionColorRef: 0x00DCE7EC,
            PreviewCanvasHex: "#F4F1EA",
            PreviewCardHex: "#FCFBF8",
            PreviewAccentHex: "#0F766E",
            PreviewSecondaryHex: "#655D52",
            PreviewTextHex: "#1C1915",
            StatusGoodHex: "#15803D",
            StatusWarnHex: "#B45309",
            StatusDangerHex: "#B91C1C",
            StatusMutedHex: "#655D52",
            ChartPrimary: new(15, 118, 110),
            ChartSecondary: new(15, 118, 110),
            ChartActive: new(15, 118, 110),
            ChartIdle: new(206, 198, 183),
            ChartLabel: new(101, 93, 82),
            ChartGrid: new(222, 215, 200),
            ChartLegend: new(28, 25, 21),
            ChartTooltipBg: new(252, 251, 248),
            ChartTooltipText: new(28, 25, 21),
            ChartCardBg: new(252, 251, 248),
            SeriesColors:
            [
                new(15, 118, 110), new(180, 83, 9), new(21, 128, 61),
                new(29, 78, 216), new(185, 28, 28), new(87, 83, 78), new(155, 145, 128)
            ],
            SeriesHex: ["#0F766E", "#B45309", "#15803D", "#1D4ED8", "#B91C1C", "#57534E", "#9B9180"]),

        new(
            Key: "Nord",
            DisplayName: "Nord",
            Description: "Matte arctic slate",
            IsDark: true,
            CaptionColorRef: 0x00332924,
            PreviewCanvasHex: "#1E222A",
            PreviewCardHex: "#2B303B",
            PreviewAccentHex: "#4C6E99",
            PreviewSecondaryHex: "#9FA8BA",
            PreviewTextHex: "#ECEFF4",
            StatusGoodHex: "#A3BE8C",
            StatusWarnHex: "#EBCB8B",
            StatusDangerHex: "#E06C75",
            StatusMutedHex: "#9FA8BA",
            ChartPrimary: new(129, 161, 193),
            ChartSecondary: new(136, 192, 208),
            ChartActive: new(129, 161, 193),
            ChartIdle: new(76, 86, 106),
            ChartLabel: new(159, 168, 186),
            ChartGrid: new(59, 66, 82),
            ChartLegend: new(236, 239, 244),
            ChartTooltipBg: new(50, 56, 70),
            ChartTooltipText: new(236, 239, 244),
            ChartCardBg: new(43, 48, 59),
            SeriesColors:
            [
                new(129, 161, 193), new(163, 190, 140), new(235, 203, 139),
                new(208, 135, 112), new(136, 192, 208), new(191, 97, 106), new(108, 118, 140)
            ],
            SeriesHex: ["#81A1C1", "#A3BE8C", "#EBCB8B", "#D08770", "#88C0D0", "#BF616A", "#6C768C"]),

        new(
            Key: "Forest",
            DisplayName: "Forest",
            Description: "Matte pine charcoal",
            IsDark: true,
            CaptionColorRef: 0x00181B15,
            PreviewCanvasHex: "#111614",
            PreviewCardHex: "#1B231F",
            PreviewAccentHex: "#15803D",
            PreviewSecondaryHex: "#93A69C",
            PreviewTextHex: "#EFF5F1",
            StatusGoodHex: "#4ADE80",
            StatusWarnHex: "#FBBF24",
            StatusDangerHex: "#F87171",
            StatusMutedHex: "#93A69C",
            ChartPrimary: new(34, 197, 94),
            ChartSecondary: new(74, 222, 128),
            ChartActive: new(34, 197, 94),
            ChartIdle: new(63, 84, 73),
            ChartLabel: new(147, 166, 156),
            ChartGrid: new(43, 56, 49),
            ChartLegend: new(239, 245, 241),
            ChartTooltipBg: new(34, 44, 39),
            ChartTooltipText: new(239, 245, 241),
            ChartCardBg: new(27, 35, 31),
            SeriesColors:
            [
                new(34, 197, 94), new(20, 184, 166), new(132, 204, 22),
                new(251, 191, 36), new(248, 113, 113), new(148, 163, 184), new(94, 115, 104)
            ],
            SeriesHex: ["#22C55E", "#14B8A6", "#84CC16", "#FBBF24", "#F87171", "#94A3B8", "#5E7368"]),

        new(
            Key: "Espresso",
            DisplayName: "Espresso",
            Description: "Warm matte charcoal",
            IsDark: true,
            CaptionColorRef: 0x0015171A,
            PreviewCanvasHex: "#141211",
            PreviewCardHex: "#211E1B",
            PreviewAccentHex: "#C2410C",
            PreviewSecondaryHex: "#A39990",
            PreviewTextHex: "#F6F3EF",
            StatusGoodHex: "#4ADE80",
            StatusWarnHex: "#FBBF24",
            StatusDangerHex: "#F87171",
            StatusMutedHex: "#A39990",
            ChartPrimary: new(234, 88, 12),
            ChartSecondary: new(251, 146, 60),
            ChartActive: new(234, 88, 12),
            ChartIdle: new(86, 77, 70),
            ChartLabel: new(163, 153, 144),
            ChartGrid: new(52, 46, 41),
            ChartLegend: new(246, 243, 239),
            ChartTooltipBg: new(42, 38, 34),
            ChartTooltipText: new(246, 243, 239),
            ChartCardBg: new(33, 30, 27),
            SeriesColors:
            [
                new(234, 88, 12), new(245, 158, 11), new(74, 222, 128),
                new(20, 184, 166), new(248, 113, 113), new(168, 162, 158), new(112, 101, 92)
            ],
            SeriesHex: ["#EA580C", "#F59E0B", "#4ADE80", "#14B8A6", "#F87171", "#A8A29E", "#70655C"])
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
