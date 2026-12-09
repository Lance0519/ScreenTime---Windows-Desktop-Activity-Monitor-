using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using ScreenTime.App.Services;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;

namespace ScreenTime.App.ViewModels;

public sealed partial class AppUsageRowVm : ObservableObject
{
    public long ApplicationId { get; init; }

    [ObservableProperty] private int _rank;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _executableName = string.Empty;
    [ObservableProperty] private string? _executablePath;
    [ObservableProperty] private string _category = AppCategories.Other;
    [ObservableProperty] private string _categorySource = CategorySources.Auto;
    [ObservableProperty] private TimeSpan _totalDuration;
    [ObservableProperty] private int _sessionCount;
    [ObservableProperty] private double _percentage;
    [ObservableProperty] private int _activeDaysCount;
    [ObservableProperty] private string _firstUsedDisplay = "—";
    [ObservableProperty] private string _lastUsedDisplay = "—";
    [ObservableProperty] private string _accentHex = "#1D4ED8";

    public string CategoryColorHex => AppCategories.GetColorHex(Category);
    public ImageSource? Icon => AppIconCache.GetIcon(ExecutablePath);
    public bool HasIcon => Icon is not null;
    public string Monogram => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName[..1].ToUpperInvariant();
    public string DurationDisplay => AnalyticsService.FormatDuration(TotalDuration);
    public string SessionsDisplay => SessionCount == 1 ? "1 session" : $"{SessionCount} sessions";
    public string PercentageDisplay => $"{Percentage:0.0}%";

    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(Monogram));
    partial void OnExecutablePathChanged(string? value)
    {
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(HasIcon));
    }
    partial void OnCategoryChanged(string value) => OnPropertyChanged(nameof(CategoryColorHex));
    partial void OnTotalDurationChanged(TimeSpan value) => OnPropertyChanged(nameof(DurationDisplay));
    partial void OnSessionCountChanged(int value) => OnPropertyChanged(nameof(SessionsDisplay));
    partial void OnPercentageChanged(double value) => OnPropertyChanged(nameof(PercentageDisplay));
}

public sealed class GoalProgressRowVm
{
    public long GoalId { get; init; }
    public long? ApplicationId { get; init; }
    public GoalType GoalType { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public TimeSpan UsedToday { get; init; }
    public TimeSpan Limit { get; init; }
    public TimeSpan Remaining { get; init; }
    public double PercentUsed { get; init; }
    public double ClampedPercent { get; init; }
    public bool IsEnabled { get; init; }
    public bool IsWarning { get; init; }
    public bool IsExceeded { get; init; }
    public bool NotifyOnWarning { get; init; } = true;
    public bool NotifyOnExceeded { get; init; } = true;
    public int DailyLimitMinutes { get; init; }

    public string UsedDisplay => AnalyticsService.FormatDuration(UsedToday);
    public string LimitDisplay => AnalyticsService.FormatDuration(Limit);
    public string RemainingDisplay => !IsEnabled
        ? "Paused"
        : IsExceeded ? "Limit reached" : $"{AnalyticsService.FormatDuration(Remaining)} left";
    public string PercentDisplay => $"{PercentUsed:0}%";
    public string StatusBadge => !IsEnabled ? "Paused" : IsExceeded ? "Exceeded" : IsWarning ? "Near Limit" : "On Track";
    public string ToggleActionLabel => IsEnabled ? "Pause" : "Enable";
    public string BarColorHex => !IsEnabled
        ? ThemeManager.Current.StatusMutedHex
        : IsExceeded
            ? ThemeManager.Current.StatusDangerHex
            : IsWarning
                ? ThemeManager.Current.StatusWarnHex
                : ThemeManager.Current.StatusGoodHex;
}

public sealed class SystemSessionRowVm
{
    public string KindLabel { get; init; } = string.Empty;
    public string StartReason { get; init; } = string.Empty;
    public string EndReason { get; init; } = string.Empty;
    public string StartLocalDisplay { get; init; } = string.Empty;
    public string EndLocalDisplay { get; init; } = string.Empty;
    public string DurationDisplay { get; init; } = string.Empty;
    public string BadgeColorHex { get; init; } = "#61615B";
}

public sealed class SessionLogRowVm
{
    public string DateDisplay { get; init; } = string.Empty;
    public string TimeRangeDisplay { get; init; } = string.Empty;
    public string DurationDisplay { get; init; } = string.Empty;
}

public sealed class DayComparisonRowVm
{
    public string DisplayName { get; init; } = string.Empty;
    public string ExecutableName { get; init; } = string.Empty;
    public string DayADisplay { get; init; } = string.Empty;
    public string DayBDisplay { get; init; } = string.Empty;
    public string DeltaDisplay { get; init; } = string.Empty;
    public string DeltaColorHex { get; init; } = "#94A3B8";
}

public sealed class CategoryUsageRowVm
{
    public string Category { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#94A3B8";
    public string DurationDisplay { get; init; } = "0m";
    public double Percentage { get; init; }
    public string PercentageDisplay => $"{Percentage:0.0}%";
    public string AppsCountDisplay { get; init; } = string.Empty;
}
