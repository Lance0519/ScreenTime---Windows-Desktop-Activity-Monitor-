using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;
using SkiaSharp;

namespace ScreenTime.App.ViewModels;

public partial class AppHistoryViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly ApplicationCategoryApiService? _categoryApiService;
    private readonly Action<long>? _onSetLimitForApp;
    private readonly Action? _onAppExcluded;
    private readonly Action? _onCategoryChanged;
    private readonly Action<string>? _notifyToast;
    private bool _suppressCategorySave;
    private bool _isSyncingList;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _selectedCategoryFilter = "All Categories";
    [ObservableProperty] private int _selectedSortIndex;
    [ObservableProperty] private int _selectedDatePresetIndex = 2; // Default: Last 7 Days
    [ObservableProperty] private DateTime _startDate = DateTime.Today.AddDays(-6);
    [ObservableProperty] private DateTime _endDate = DateTime.Today;
    [ObservableProperty] private bool _hasApplications;
    [ObservableProperty] private bool _isCategorizing;

    [ObservableProperty] private AppUsageRowVm? _selectedApp;
    [ObservableProperty] private bool _hasSelectedApp;
    [ObservableProperty] private string _detailAppName = "Select an application";
    [ObservableProperty] private string _detailExecutable = string.Empty;
    [ObservableProperty] private string _detailCategory = AppCategories.Other;
    [ObservableProperty] private string _detailCategorySource = CategorySources.Auto;
    [ObservableProperty] private string _detailCategoryStatus = string.Empty;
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
    [ObservableProperty] private bool _hasComparisonRows;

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
        ApplicationCategoryApiService? categoryApiService = null,
        Action<long>? onSetLimitForApp = null,
        Action? onAppExcluded = null,
        Action? onCategoryChanged = null,
        Action<string>? notifyToast = null)
    {
        _repository = repository;
        _analytics = analytics;
        _categoryApiService = categoryApiService;
        _onSetLimitForApp = onSetLimitForApp;
        _onAppExcluded = onAppExcluded;
        _onCategoryChanged = onCategoryChanged;
        _notifyToast = notifyToast;
    }

    partial void OnSearchQueryChanged(string value) => RefreshList();
    partial void OnSelectedCategoryFilterChanged(string value) => RefreshList();
    partial void OnSelectedSortIndexChanged(int value) => RefreshList();

    partial void OnDetailCategoryChanged(string value)
    {
        if (_suppressCategorySave || _isSyncingList || SelectedApp is null || string.IsNullOrWhiteSpace(value)) return;
        var normalized = AppCategories.Normalize(value);
        if (string.Equals(SelectedApp.Category, normalized, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(SelectedApp.CategorySource, CategorySources.Manual, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var appId = SelectedApp.ApplicationId;
        var appName = SelectedApp.DisplayName;
        _repository.SetApplicationCategory(appId, normalized, CategorySources.Manual);
        SelectedApp.Category = normalized;
        SelectedApp.CategorySource = CategorySources.Manual;
        DetailCategorySource = CategorySources.Manual;
        DetailCategoryStatus = "Saved manually (won't be overwritten automatically)";
        _onCategoryChanged?.Invoke();
        _notifyToast?.Invoke($"Categorized {appName} as {normalized}");

        // Only re-filter list if an active category filter might exclude the updated row
        if (!string.Equals(SelectedCategoryFilter, "All Categories", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(SelectedCategoryFilter, normalized, StringComparison.OrdinalIgnoreCase))
        {
            RefreshList();
        }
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
        if (_isSyncingList) return;
        DetailCategoryStatus = string.Empty;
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
    private void ResetFilters()
    {
        SearchQuery = string.Empty;
        SelectedCategoryFilter = "All Categories";
        SelectedDatePresetIndex = 2;
        RefreshList();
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
    private async Task DetectSelectedAppCategoryAsync()
    {
        if (SelectedApp is null || _categoryApiService is null || IsCategorizing) return;

        var app = SelectedApp;
        IsCategorizing = true;
        DetailCategoryStatus = $"Looking up {app.DisplayName} via online API...";
        try
        {
            var result = await _categoryApiService.ResolveAndApplyForApplicationAsync(app.ApplicationId, forceRefresh: true);
            if (result.Resolved && !string.IsNullOrWhiteSpace(result.Category))
            {
                var source = string.Equals(result.Provider, "Local Rules", StringComparison.OrdinalIgnoreCase)
                    ? CategorySources.Auto
                    : CategorySources.Api;
                app.Category = result.Category;
                app.CategorySource = source;

                if (SelectedApp?.ApplicationId == app.ApplicationId)
                {
                    SetDetailCategorySilently(result.Category, source);
                    DetailCategoryStatus = $"Detected {result.Category} via {result.Provider}";
                }

                _onCategoryChanged?.Invoke();
                _notifyToast?.Invoke($"{app.DisplayName} → {result.Category} ({result.Provider})");

                if (!string.Equals(SelectedCategoryFilter, "All Categories", StringComparison.OrdinalIgnoreCase))
                {
                    RefreshList();
                }
            }
            else if (result.HadNetworkError)
            {
                if (SelectedApp?.ApplicationId == app.ApplicationId)
                {
                    DetailCategoryStatus = "Online lookup unavailable — check your internet connection";
                }
                _notifyToast?.Invoke("Online lookup unavailable — check your internet connection");
            }
            else
            {
                if (SelectedApp?.ApplicationId == app.ApplicationId)
                {
                    DetailCategoryStatus = "No online match found — choose a category manually";
                }
                _notifyToast?.Invoke($"No online category match found for {app.DisplayName}");
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("DetectSelectedAppCategoryAsync", ex);
            if (SelectedApp?.ApplicationId == app.ApplicationId)
            {
                DetailCategoryStatus = "Online lookup unavailable — check your connection";
            }
            _notifyToast?.Invoke("Online category lookup failed");
        }
        finally
        {
            IsCategorizing = false;
        }
    }

    [RelayCommand]
    private async Task AutoCategorizeAllAsync()
    {
        if (_categoryApiService is null || IsCategorizing) return;

        IsCategorizing = true;
        try
        {
            var summary = await _categoryApiService.CategorizeUncategorizedApplicationsAsync(forceRefresh: true);
            _onCategoryChanged?.Invoke();
            RefreshList();

            if (summary.TotalUpdatedCount > 0)
            {
                _notifyToast?.Invoke($"Categorized {summary.TotalUpdatedCount} app(s) ({summary.LocalUpdatedCount} local, {summary.ApiUpdatedCount} via API)");
            }
            else if (summary.CheckedCount == 0)
            {
                _notifyToast?.Invoke("All applications are already categorized");
            }
            else if (summary.NetworkErrorCount > 0)
            {
                _notifyToast?.Invoke("Online lookup unavailable — check your internet connection");
            }
            else
            {
                _notifyToast?.Invoke($"Checked {summary.CheckedCount} uncategorized app(s) — no new online matches");
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("AutoCategorizeAllAsync", ex);
            _notifyToast?.Invoke("Auto-categorization failed — check your internet connection");
        }
        finally
        {
            IsCategorizing = false;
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
        SelectedCategoryFilter = "All Categories";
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

    public void FocusCategory(string category)
    {
        SearchQuery = string.Empty;
        var normalized = AppCategories.Normalize(category);
        if (string.Equals(SelectedCategoryFilter, normalized, StringComparison.OrdinalIgnoreCase))
        {
            RefreshList();
        }
        else
        {
            SelectedCategoryFilter = normalized;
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

        // Sync Applications collection IN-PLACE so background 5s refreshes never clear selection
        // or forcibly close the Category ComboBox dropdown while the user is choosing a category!
        _isSyncingList = true;
        try
        {
            var existingById = Applications.ToDictionary(a => a.ApplicationId);
            var targetIds = new HashSet<long>(items.Select(i => i.ApplicationId));

            // Remove rows that are no longer in the filtered list
            for (var i = Applications.Count - 1; i >= 0; i--)
            {
                if (!targetIds.Contains(Applications[i].ApplicationId))
                {
                    Applications.RemoveAt(i);
                }
            }

            // Update existing rows in-place and place them in sorted order
            for (var targetIndex = 0; targetIndex < items.Count; targetIndex++)
            {
                var item = items[targetIndex];
                if (existingById.TryGetValue(item.ApplicationId, out var row))
                {
                    UpdateRowInPlace(row, item, targetIndex + 1);
                    var currentIndex = Applications.IndexOf(row);
                    if (currentIndex >= 0 && currentIndex != targetIndex)
                    {
                        Applications.Move(currentIndex, targetIndex);
                    }
                }
                else
                {
                    var created = CreateRowVm(item, targetIndex + 1);
                    if (targetIndex < Applications.Count)
                    {
                        Applications.Insert(targetIndex, created);
                    }
                    else
                    {
                        Applications.Add(created);
                    }
                }
            }

            HasApplications = Applications.Count > 0;
            var reselect = previouslySelectedId.HasValue
                ? Applications.FirstOrDefault(a => a.ApplicationId == previouslySelectedId.Value)
                : null;
            var nextSelected = reselect ?? Applications.FirstOrDefault();

            var selectionChanged = !ReferenceEquals(SelectedApp, nextSelected);
            if (selectionChanged)
            {
                SelectedApp = nextSelected;
                DetailCategoryStatus = string.Empty;
            }
        }
        finally
        {
            _isSyncingList = false;
        }

        LoadSelectedAppDetail(SelectedApp);
    }

    private static AppUsageRowVm CreateRowVm(ApplicationUsageSummary item, int rank) => new()
    {
        ApplicationId = item.ApplicationId,
        Rank = rank,
        DisplayName = item.DisplayName,
        ExecutableName = item.ExecutableName,
        ExecutablePath = item.ExecutablePath,
        Category = item.Category,
        CategorySource = item.CategorySource,
        TotalDuration = item.TotalDuration,
        SessionCount = item.SessionCount,
        Percentage = item.PercentageOfActive,
        ActiveDaysCount = item.ActiveDaysCount,
        FirstUsedDisplay = item.FirstUsedLocal?.ToString("MMM d, HH:mm") ?? "—",
        LastUsedDisplay = item.LastUsedLocal?.ToString("MMM d, HH:mm") ?? "—"
    };

    private static void UpdateRowInPlace(AppUsageRowVm row, ApplicationUsageSummary item, int rank)
    {
        row.Rank = rank;
        row.DisplayName = item.DisplayName;
        row.ExecutableName = item.ExecutableName;
        row.ExecutablePath = item.ExecutablePath;
        row.Category = item.Category;
        row.CategorySource = item.CategorySource;
        row.TotalDuration = item.TotalDuration;
        row.SessionCount = item.SessionCount;
        row.Percentage = item.PercentageOfActive;
        row.ActiveDaysCount = item.ActiveDaysCount;
        row.FirstUsedDisplay = item.FirstUsedLocal?.ToString("MMM d, HH:mm") ?? "—";
        row.LastUsedDisplay = item.LastUsedLocal?.ToString("MMM d, HH:mm") ?? "—";
    }

    private void SetDetailCategorySilently(string category, string source)
    {
        _suppressCategorySave = true;
        try
        {
            DetailCategory = AppCategories.Normalize(category);
            DetailCategorySource = CategorySources.Normalize(source);
        }
        finally
        {
            _suppressCategorySave = false;
        }
    }

    private void LoadSelectedAppDetail(AppUsageRowVm? app)
    {
        if (app is null)
        {
            HasSelectedApp = false;
            DetailAppName = "Select an application";
            DetailExecutable = string.Empty;
            SetDetailCategorySilently(AppCategories.Other, CategorySources.Auto);
            DetailCategoryStatus = string.Empty;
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
        SetDetailCategorySilently(app.Category, app.CategorySource);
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
                Fill = new SolidColorPaint(theme.ChartPrimary),
                MaxBarWidth = 20,
                Rx = 3,
                Ry = 3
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
        HasComparisonRows = ComparisonRows.Count > 0;
    }
}
