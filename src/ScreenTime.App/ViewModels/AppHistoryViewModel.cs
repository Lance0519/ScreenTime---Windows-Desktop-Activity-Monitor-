using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;
using SkiaSharp;

namespace ScreenTime.App.ViewModels;

public partial class AppHistoryViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly Action<long>? _onSetLimitForApp;
    private readonly Action? _onAppExcluded;
    private readonly Action<string>? _notifyToast;
    private bool _suppressCategorySave;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedCategoryFilter = "All Categories";
    [ObservableProperty] private int _selectedSortIndex;
    [ObservableProperty] private int _selectedDatePresetIndex = 2; // Default: Last 7 Days
    [ObservableProperty] private DateTime _startDate = DateTime.Today.AddDays(-6);
    [ObservableProperty] private DateTime _endDate = DateTime.Today;
    [ObservableProperty] private bool _hasApplications;

    [ObservableProperty] private AppUsageRowVm? _selectedApp;
    [ObservableProperty] private bool _hasSelectedApp;
    [ObservableProperty] private string _detailAppName = "Select an application";
    [ObservableProperty] private string _detailExecutable = string.Empty;
    [ObservableProperty] private string _detailCategory = AppCategories.Other;
    [ObservableProperty] private string _detailTotalDuration = "0m";
    [ObservableProperty] private string _detailDailyAverage = "0m";
    [ObservableProperty] private string _detailSessions = "0";
    [ObservableProperty] private string _detailShare = "0%";
    [ObservableProperty] private string _detailFirstLast = "—";

    [ObservableProperty] private ISeries[] _detailSeries = [];
    [ObservableProperty] private Axis[] _detailXAxes = [];
    [ObservableProperty] private Axis[] _detailYAxes = [];
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipTextPaint = new SolidColorPaint(new SKColor(241, 245, 249));
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipBackgroundPaint = new SolidColorPaint(new SKColor(15, 23, 42, 242));

    // Day-to-day comparison
    [ObservableProperty] private DateTime _compareDateA = DateTime.Today.AddDays(-1);
    [ObservableProperty] private DateTime _compareDateB = DateTime.Today;
    [ObservableProperty] private string _compareHeaderA = "Yesterday";
    [ObservableProperty] private string _compareHeaderB = "Today";

    public ObservableCollection<AppUsageRowVm> Applications { get; } = new();
    public ObservableCollection<SessionLogRowVm> RecentSessions { get; } = new();
    public ObservableCollection<DayComparisonRowVm> ComparisonRows { get; } = new();

    public string[] DatePresets { get; } = ["Today", "Yesterday", "Last 7 Days", "Last 30 Days", "All Time", "Custom Range"];
    public string[] SortOptions { get; } = ["Usage (High → Low)", "Usage (Low → High)", "Name (A → Z)", "Name (Z → A)", "Sessions (Most)"];
    public IReadOnlyList<string> CategoryFilterOptions { get; } = ["All Categories", .. AppCategories.All];
    public IReadOnlyList<string> EditableCategories => AppCategories.All;

    public AppHistoryViewModel(
        ScreenTimeRepository repository,
        AnalyticsService analytics,
        Action<long>? onSetLimitForApp = null,
        Action? onAppExcluded = null,
        Action<string>? notifyToast = null)
    {
        _repository = repository;
        _analytics = analytics;
        _onSetLimitForApp = onSetLimitForApp;
        _onAppExcluded = onAppExcluded;
        _notifyToast = notifyToast;
    }

    partial void OnSearchQueryChanged(string value) => RefreshList();
    partial void OnSelectedCategoryFilterChanged(string value) => RefreshList();
    partial void OnSelectedSortIndexChanged(int value) => RefreshList();
    partial void OnDetailCategoryChanged(string value)
    {
        if (_suppressCategorySave || SelectedApp is null || string.IsNullOrWhiteSpace(value)) return;
        if (string.Equals(SelectedApp.Category, value, StringComparison.OrdinalIgnoreCase)) return;

        var appId = SelectedApp.ApplicationId;
        var appName = SelectedApp.DisplayName;
        _repository.SetApplicationCategory(appId, value);
        _notifyToast?.Invoke($"Categorized {appName} as {value}");
        RefreshList();
    }
    partial void OnStartDateChanged(DateTime value)
    {
        if (SelectedDatePresetIndex == 5) RefreshList();
    }
    partial void OnEndDateChanged(DateTime value)
    {
        if (SelectedDatePresetIndex == 5) RefreshList();
    }

    partial void OnSelectedDatePresetIndexChanged(int value)
    {
        var today = DateTime.Today;
        switch (value)
        {
            case 0: // Today
                StartDate = today;
                EndDate = today;
                break;
            case 1: // Yesterday
                StartDate = today.AddDays(-1);
                EndDate = today.AddDays(-1);
                break;
            case 2: // Last 7 Days
                StartDate = today.AddDays(-6);
                EndDate = today;
                break;
            case 3: // Last 30 Days
                StartDate = today.AddDays(-29);
                EndDate = today;
                break;
            case 4: // All Time
                var earliest = _repository.GetEarliestRecordedDate();
                StartDate = earliest.HasValue ? earliest.Value.ToDateTime(TimeOnly.MinValue) : today.AddDays(-29);
                EndDate = today;
                break;
        }
        RefreshList();
    }

    partial void OnSelectedAppChanged(AppUsageRowVm? value)
    {
        LoadSelectedAppDetail(value);
    }

    partial void OnCompareDateAChanged(DateTime value) => RefreshComparison();
    partial void OnCompareDateBChanged(DateTime value) => RefreshComparison();

    [RelayCommand]
    private void ClearSearch()
    {
        SearchQuery = string.Empty;
    }

    [RelayCommand]
    private void SetLimitForSelectedApp()
    {
        if (SelectedApp is not null)
        {
            _onSetLimitForApp?.Invoke(SelectedApp.ApplicationId);
        }
    }

    [RelayCommand]
    private void ExcludeSelectedApp()
    {
        if (SelectedApp is null) return;
        var app = SelectedApp;
        var res = MessageBox.Show(
            $"Hide \"{app.DisplayName}\" ({app.ExecutableName}) from tracking and reports?\n\nYou can re-enable or manage excluded apps in Settings anytime.",
            "Exclude Application",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Yes)
        {
            _repository.SetApplicationExcluded(app.ApplicationId, true);
            var settings = _repository.LoadSettings();
            if (!settings.CustomExcludedExecutables.Contains(app.ExecutableName, StringComparer.OrdinalIgnoreCase))
            {
                settings.CustomExcludedExecutables.Add(app.ExecutableName);
                _repository.SaveSettings(settings);
            }
            _onAppExcluded?.Invoke();
            Refresh();
        }
    }

    public void FocusApplication(long applicationId)
    {
        SearchQuery = string.Empty;
        if (SelectedDatePresetIndex != 2 && SelectedDatePresetIndex != 0)
        {
            SelectedDatePresetIndex = 2;
        }
        else
        {
            RefreshList();
        }

        var match = Applications.FirstOrDefault(a => a.ApplicationId == applicationId);
        if (match is not null)
        {
            SelectedApp = match;
        }
    }

    [RelayCommand]
    public void Refresh()
    {
        RefreshList();
        RefreshComparison();
    }

    private void RefreshList()
    {
        var s = DateOnly.FromDateTime(StartDate <= EndDate ? StartDate : EndDate);
        var e = DateOnly.FromDateTime(EndDate >= StartDate ? EndDate : StartDate);
        var sort = SelectedSortIndex switch
        {
            1 => AppSortBy.DurationAscending,
            2 => AppSortBy.NameAscending,
            3 => AppSortBy.NameDescending,
            4 => AppSortBy.SessionsDescending,
            _ => AppSortBy.DurationDescending
        };

        var previouslySelectedId = SelectedApp?.ApplicationId;
        var items = _analytics.GetApplicationUsageRange(s, e, SearchQuery, sort, SelectedCategoryFilter);

        Applications.Clear();
        int rank = 1;
        AppUsageRowVm? reselect = null;
        foreach (var item in items)
        {
            var row = new AppUsageRowVm
            {
                ApplicationId = item.ApplicationId,
                Rank = rank++,
                DisplayName = item.DisplayName,
                ExecutableName = item.ExecutableName,
                ExecutablePath = item.ExecutablePath,
                Category = item.Category,
                TotalDuration = item.TotalDuration,
                SessionCount = item.SessionCount,
                Percentage = item.PercentageOfActive,
                ActiveDaysCount = item.ActiveDaysCount,
                FirstUsedDisplay = item.FirstUsedLocal?.ToString("MMM d, HH:mm") ?? "—",
                LastUsedDisplay = item.LastUsedLocal?.ToString("MMM d, HH:mm") ?? "—"
            };
            Applications.Add(row);
            if (previouslySelectedId.HasValue && row.ApplicationId == previouslySelectedId.Value)
            {
                reselect = row;
            }
        }

        HasApplications = Applications.Count > 0;
        SelectedApp = reselect ?? Applications.FirstOrDefault();
    }

    private void LoadSelectedAppDetail(AppUsageRowVm? app)
    {
        if (app is null)
        {
            HasSelectedApp = false;
            DetailAppName = "Select an application";
            DetailExecutable = string.Empty;
            RecentSessions.Clear();
            DetailSeries = [];
            return;
        }

        HasSelectedApp = true;
        var s = DateOnly.FromDateTime(StartDate <= EndDate ? StartDate : EndDate);
        var e = DateOnly.FromDateTime(EndDate >= StartDate ? EndDate : StartDate);

        var chartStart = (e.DayNumber - s.DayNumber) < 6 ? e.AddDays(-6) : s;
        var report = _analytics.GetApplicationDetail(app.ApplicationId, chartStart, e);

        DetailAppName = app.DisplayName;
        DetailExecutable = app.ExecutableName;
        _suppressCategorySave = true;
        DetailCategory = app.Category;
        _suppressCategorySave = false;
        DetailTotalDuration = app.DurationDisplay;
        DetailDailyAverage = AnalyticsService.FormatDuration(report.DailyAverage);
        DetailSessions = app.SessionCount.ToString();
        DetailShare = app.PercentageDisplay;
        DetailFirstLast = $"{app.FirstUsedDisplay} → {app.LastUsedDisplay}";

        var theme = ThemeManager.Current;
        var labelPaint = new SolidColorPaint(theme.ChartLabel);
        var gridPaint = new SolidColorPaint(theme.ChartGrid) { StrokeThickness = 1 };
        TooltipTextPaint = new SolidColorPaint(theme.ChartTooltipText);
        TooltipBackgroundPaint = new SolidColorPaint(theme.ChartTooltipBg);

        DetailSeries =
        [
            new ColumnSeries<double>
            {
                Name = app.DisplayName,
                Values = report.DailyHistory.Select(d => Math.Round(d.ActiveTime.TotalMinutes, 1)).ToArray(),
                Fill = new SolidColorPaint(theme.ChartSecondary),
                MaxBarWidth = 22,
                Rx = 4,
                Ry = 4
            }
        ];
        DetailXAxes =
        [
            new Axis
            {
                Labels = report.DailyHistory.Select(d => d.Label).ToArray(),
                LabelsPaint = labelPaint,
                TextSize = 11
            }
        ];
        DetailYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = labelPaint,
                SeparatorsPaint = gridPaint,
                TextSize = 11,
                Labeler = v => v >= 60 ? $"{v / 60:0.#}h" : $"{v:0}m"
            }
        ];

        RecentSessions.Clear();
        foreach (var session in report.RecentSessions.Take(15))
        {
            var localStart = session.StartUtc.ToLocalTime();
            var localEnd = session.EndUtc.ToLocalTime();
            RecentSessions.Add(new SessionLogRowVm
            {
                DateDisplay = localStart.ToString("MMM d"),
                TimeRangeDisplay = $"{localStart:HH:mm:ss} – {localEnd:HH:mm:ss}",
                DurationDisplay = AnalyticsService.FormatDuration(TimeSpan.FromSeconds(session.DurationSeconds))
            });
        }
    }

    private void RefreshComparison()
    {
        var dayA = DateOnly.FromDateTime(CompareDateA);
        var dayB = DateOnly.FromDateTime(CompareDateB);
        CompareHeaderA = dayA.ToString("MMM d");
        CompareHeaderB = dayB.ToString("MMM d");

        var theme = ThemeManager.Current;
        var rows = _analytics.CompareDays(dayA, dayB);
        ComparisonRows.Clear();
        foreach (var item in rows.Take(20))
        {
            var delta = item.Delta;
            var absDelta = delta.Duration();
            var deltaText = absDelta.TotalSeconds < 30
                ? "Same"
                : (delta >= TimeSpan.Zero ? "+" : "-") + AnalyticsService.FormatDuration(absDelta);
            var color = absDelta.TotalSeconds < 30
                ? theme.StatusMutedHex
                : delta > TimeSpan.Zero ? theme.StatusWarnHex : theme.StatusGoodHex;

            ComparisonRows.Add(new DayComparisonRowVm
            {
                DisplayName = item.DisplayName,
                ExecutableName = item.ExecutableName,
                DayADisplay = AnalyticsService.FormatDuration(item.DayADuration),
                DayBDisplay = AnalyticsService.FormatDuration(item.DayBDuration),
                DeltaDisplay = deltaText,
                DeltaColorHex = color
            });
        }
    }
}
