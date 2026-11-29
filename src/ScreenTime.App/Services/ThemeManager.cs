using System.Windows;

namespace ScreenTime.App.Services;

public static class ThemeManager
{
    public static string CurrentTheme { get; private set; } = "Dark";
    public static bool IsDark => string.Equals(CurrentTheme, "Dark", StringComparison.OrdinalIgnoreCase);

    public static void ApplyTheme(string theme)
    {
        var normalized = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        CurrentTheme = normalized;

        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var dicts = app.Resources.MergedDictionaries;
        for (var i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source?.OriginalString ?? string.Empty;
            if (src.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                dicts.RemoveAt(i);
            }
        }

        var uri = new Uri($"pack://application:,,,/ScreenTime;component/Themes/{normalized}Theme.xaml", UriKind.Absolute);
        dicts.Insert(0, new ResourceDictionary { Source = uri });

        foreach (Window win in app.Windows)
        {
            WindowChromeHelper.ApplyTitleBarTheme(win, IsDark);
        }
    }
}
