using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using SkiaSharp;

namespace ScreenTime.App.ViewModels;

public sealed class BreakdownLegendItemVm
{
    public string Name { get; init; } = string.Empty;
    public string ShareText { get; init; } = string.Empty;
    public string DurationText { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#6366F1";
}

public partial class DashboardViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly GoalService _goalService;
    private readonly Action<long>? _onSelectApp;
    private readonly Action<string>? _onSelectCategory;
    private readonly Action? _onOpenGoals;

    private string _lastChartTheme = string.Empty;
    private int _lastTrendDays = -1;
    private bool _hourlyInitialized;
    private bool _weeklyInitialized;
    private bool _followToday = true;

    private readonly ObservableCollection<double> _hourlyActiveValues = new(new double[24]);
    private readonly ObservableCollection<double> _hourlyIdleValues = new(new double[24]);
    private readonly ObservableCollection<double> _weeklyCurrentValues = new(new double[7]);
    private readonly ObservableCollection<double> _weeklyPreviousValues = new(new double[7]);

    // Date navigation on Dashboard
    [ObservableProperty] private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Now);
    [ObservableProperty] private string _selectedDateLabel = "Today";
    [ObservableProperty] private bool _isViewingToday = true;

    // KPI cards
    [ObservableProperty] private string _totalKpiHeader = "TODAY'S SCREEN TIME";
    [ObservableProperty] private string _appsKpiHeader = "APPS USED TODAY";
    [ObservableProperty] private string _topAppsSectionTitle = "Most-Used Applications Today";
    [ObservableProperty] private string _todayTotalDisplay = "0m";
    [ObservableProperty] private string _todayTotalSubtitle = "0 active sessions";
    [ObservableProperty] private string _activeTimeDisplay = "0m";
    [ObservableProperty] private string _activeTimeSubtitle = "No activity recorded yet";
    [ObservableProperty] private string _idleTimeDisplay = "0m";
    [ObservableProperty] private string _idleTimeSubtitle = "Idle threshold: 5m";
    [ObservableProperty] private string _mostUsedAppName = "—";
    [ObservableProperty] private string _mostUsedAppSubtitle = "Waiting for activity";
    [ObservableProperty] private string _appsUsedCountDisplay = "0";
    [ObservableProperty] private string _appsUsedSubtitle = "All foreground apps tracked";
    [ObservableProperty] private string _focusRatioText = "0% active";

    // Daily goal quick-strip on Dashboard
    [ObservableProperty] private bool _hasDailyGoal;
    [ObservableProperty] private string _dailyGoalSummary = "Set a daily target in Goals to track your screen time limit.";
    [ObservableProperty] private double _dailyGoalPercent;
    [ObservableProperty] private string _dailyGoalBadgeText = "No Target";
    [ObservableProperty] private string _dailyGoalBarColor = "#10B981";

    [ObservableProperty] private string _weeklyDeltaBadge = "0% vs last week";
    [ObservableProperty] private string _weeklySummarySubtitle = "This week vs last week";
    [ObservableProperty] private int _selectedTrendDays = 7;
    [ObservableProperty] private bool _hasTopApplications;
    [ObservableProperty] private bool _hasCategories;

    [ObservableProperty] private ISeries[] _hourlySeries = [];
    [ObservableProperty] private Axis[] _hourlyXAxes = [];
    [ObservableProperty] private Axis[] _hourlyYAxes = [];

    [ObservableProperty] private ISeries[] _breakdownSeries = [];

    [ObservableProperty] private ISeries[] _trendSeries = [];
    [ObservableProperty] private Axis[] _trendXAxes = [];
    [ObservableProperty] private Axis[] _trendYAxes = [];
    [ObservableProperty] private RectangularSection[] _trendSections = [];

    [ObservableProperty] private ISeries[] _weeklySeries = [];
    [ObservableProperty] private Axis[] _weeklyXAxes = [];
    [ObservableProperty] private Axis[] _weeklyYAxes = [];

    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipTextPaint = new SolidColorPaint(new SKColor(241, 245, 249));
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipBackgroundPaint = new SolidColorPaint(new SKColor(15, 23, 42, 242));

    public ObservableCollection<AppUsageRowVm> TopApplications { get; } = new();
    public ObservableCollection<BreakdownLegendItemVm> BreakdownLegend { get; } = new();
    public ObservableCollection<CategoryUsageRowVm> CategoryBreakdown { get; } = new();

    public DashboardViewModel(
        ScreenTimeRepository repository,
        AnalyticsService analytics,
        GoalService goalService,
        Action<long>? onSelectApp = null,
        Action<string>? onSelectCategory = null,
        Action? onOpenGoals = null)
    {
        _repository = repository;
        _analytics = analytics;
        _goalService = goalService;
        _onSelectApp = onSelectApp;
        _onSelectCategory = onSelectCategory;
        _onOpenGoals = onOpenGoals;
    }

    partial void OnSelectedTrendDaysChanged(int value)
    {
        Refresh();
    }

    [RelayCommand]
    private void ShiftDay(object? param)
    {
        if (param is not string s || !int.TryParse(s, out var delta)) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var candidate = SelectedDate.AddDays(delta);
        if (candidate > today)
        {
            candidate = today;
        }
        SelectedDate = candidate;
        _followToday = candidate == today;
        Refresh();
    }

    [RelayCommand]
    private void JumpToToday()
    {
        _followToday = true;
        SelectedDate = DateOnly.FromDateTime(DateTime.Now);
        Refresh();
    }

    [RelayCommand]
    private void OpenAppDetail(object? param)
    {
        if (param is long appId)
        {
            _onSelectApp?.Invoke(appId);
        }
    }

    [RelayCommand]
    private void OpenCategory(object? param)
    {
        if (param is string category && !string.IsNullOrWhiteSpace(category))
        {
            _onSelectCategory?.Invoke(category);
        }
    }

    [RelayCommand]
    private void OpenGoals()
    {
        _onOpenGoals?.Invoke();
    }

    public void Refresh()
    {
        var realToday = DateOnly.FromDateTime(DateTime.Now);
        // Automatically roll forward whenever the user was following Today (including overnight sleep/wake).
        if (_followToday && SelectedDate != realToday)
        {
            SelectedDate = realToday;
        }
        if (SelectedDate > realToday)
        {
            SelectedDate = realToday;
            _followToday = true;
        }

        var targetDate = SelectedDate;
        IsViewingToday = targetDate == realToday;
        var isYesterday = targetDate == realToday.AddDays(-1);

        SelectedDateLabel = IsViewingToday
            ? $"Today · {targetDate.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}"
            : isYesterday
                ? $"Yesterday · {targetDate.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}"
                : targetDate.ToString("dddd, MMM d, yyyy", CultureInfo.InvariantCulture);

        TotalKpiHeader = IsViewingToday ? "TODAY'S SCREEN TIME" : "TOTAL SCREEN TIME";
        AppsKpiHeader = IsViewingToday ? "APPS USED TODAY" : "APPS USED";
        TopAppsSectionTitle = IsViewingToday
            ? "Most-Used Applications Today"
            : $"Most-Used Applications ({targetDate.ToString("MMM d", CultureInfo.InvariantCulture)})";

        var theme = ThemeManager.Current;
        var settings = _repository.LoadSettings();
        var overview = _analytics.GetDailyOverview(targetDate);
        var priorDayOverview = _analytics.GetDailyOverview(targetDate.AddDays(-1));
        var trend = _analytics.GetDailyTrend(targetDate, SelectedTrendDays);
        var weekly = _analytics.GetWeeklyComparison(targetDate);
        var goals = _goalService.GetGoalProgressForDate(targetDate, overview);
        var dailyGoal = goals.FirstOrDefault(g => g.Goal.GoalType == GoalType.DailyTotal && g.Goal.IsEnabled);

        // Overview Cards
        TodayTotalDisplay = AnalyticsService.FormatDuration(overview.TotalScreenTime);
        var sessionsText = overview.ActiveSessionCount == 1 ? "1 session" : $"{overview.ActiveSessionCount} sessions";
        if (priorDayOverview.ActiveTime.TotalMinutes >= 1)
        {
            var diff = overview.ActiveTime - priorDayOverview.ActiveTime;
            var absDiff = diff.Duration();
            var diffLabel = absDiff.TotalMinutes < 1
                ? "same as prior day"
                : $"{(diff >= TimeSpan.Zero ? "+" : "-")}{AnalyticsService.FormatDuration(absDiff)} vs prior day";
            TodayTotalSubtitle = $"{sessionsText} · {diffLabel}";
        }
        else
        {
            TodayTotalSubtitle = IsViewingToday ? $"{sessionsText} today" : sessionsText;
        }

        ActiveTimeDisplay = AnalyticsService.FormatDuration(overview.ActiveTime);
        ActiveTimeSubtitle = overview.FirstActivityLocal.HasValue
            ? $"First {overview.FirstActivityLocal:HH:mm} · Last {overview.LastActivityLocal:HH:mm}"
            : (IsViewingToday ? "Tracking automatically in background" : "No active usage recorded");

        IdleTimeDisplay = AnalyticsService.FormatDuration(overview.IdleTime);
        var totalSecs = overview.TotalScreenTime.TotalSeconds;
        var idlePct = totalSecs > 0 ? Math.Round(overview.IdleTime.TotalSeconds / totalSecs * 100, 0) : 0;
        var activePct = totalSecs > 0 ? Math.Round(overview.ActiveTime.TotalSeconds / totalSecs * 100, 0) : 0;
        IdleTimeSubtitle = $"{idlePct:0}% of total · {settings.IdleThresholdSeconds / 60}m threshold";
        FocusRatioText = $"{activePct:0}% active ratio";

        if (overview.MostUsedApplication is not null)
        {
            MostUsedAppName = overview.MostUsedApplication.DisplayName;
            MostUsedAppSubtitle = $"{AnalyticsService.FormatDuration(overview.MostUsedApplication.TotalDuration)} ({overview.MostUsedApplication.PercentageOfActive:0.0}%)";
        }
        else
        {
            MostUsedAppName = "—";
            MostUsedAppSubtitle = "No foreground usage yet";
        }

        AppsUsedCountDisplay = overview.ApplicationsUsedCount.ToString();
        AppsUsedSubtitle = dailyGoal is not null
            ? $"Goal: {dailyGoal.PercentUsed:0}% of {AnalyticsService.FormatDuration(dailyGoal.Limit)}"
            : "All foreground apps tracked";

        // Daily Goal Progress Strip
        if (dailyGoal is not null)
        {
            HasDailyGoal = true;
            DailyGoalPercent = dailyGoal.ClampedPercent;
            DailyGoalBadgeText = dailyGoal.IsExceeded ? "Limit Reached" : dailyGoal.IsWarning ? "Near Limit" : "On Track";
            DailyGoalBarColor = dailyGoal.IsExceeded
                ? theme.StatusDangerHex
                : dailyGoal.IsWarning
                    ? theme.StatusWarnHex
                    : theme.StatusGoodHex;
            var dayWord = IsViewingToday ? "today" : $"on {targetDate:MMM d}";
            DailyGoalSummary = dailyGoal.IsExceeded
                ? $"{AnalyticsService.FormatDuration(dailyGoal.UsedToday)} used {dayWord} (over {AnalyticsService.FormatDuration(dailyGoal.Limit)} daily target, {dailyGoal.PercentUsed:0}%)"
                : $"{AnalyticsService.FormatDuration(dailyGoal.UsedToday)} of {AnalyticsService.FormatDuration(dailyGoal.Limit)} used {dayWord} ({AnalyticsService.FormatDuration(dailyGoal.Remaining)} remaining)";
        }
        else
        {
            HasDailyGoal = false;
            DailyGoalPercent = 0;
            DailyGoalBadgeText = "No Target";
            DailyGoalBarColor = theme.PreviewAccentHex;
            DailyGoalSummary = "Set a daily target in Goals to track your screen time limit.";
        }

        CategoryBreakdown.Clear();
        foreach (var cat in overview.CategoryBreakdown)
        {
            CategoryBreakdown.Add(new CategoryUsageRowVm
            {
                Category = cat.Category,
                ColorHex = cat.ColorHex,
                DurationDisplay = AnalyticsService.FormatDuration(cat.TotalDuration),
                Percentage = cat.PercentageOfActive,
                AppsCountDisplay = cat.ApplicationCount == 1 ? "1 app" : $"{cat.ApplicationCount} apps"
            });
        }
        HasCategories = CategoryBreakdown.Count > 0;

        // Top applications ranking list (uses active theme's series palette!)
        var seriesHex = theme.SeriesHex;
        var seriesColors = theme.SeriesColors;

        TopApplications.Clear();
        var rank = 1;
        foreach (var app in overview.TopApplications.Take(10))
        {
            TopApplications.Add(new AppUsageRowVm
            {
                ApplicationId = app.ApplicationId,
                Rank = rank,
                DisplayName = app.DisplayName,
                ExecutableName = app.ExecutableName,
                ExecutablePath = app.ExecutablePath,
                Category = app.Category,
                TotalDuration = app.TotalDuration,
                SessionCount = app.SessionCount,
                Percentage = app.PercentageOfActive,
                FirstUsedDisplay = app.FirstUsedLocal?.ToString("HH:mm") ?? "—",
                LastUsedDisplay = app.LastUsedLocal?.ToString("HH:mm") ?? "—",
                AccentHex = seriesHex[(rank - 1) % seriesHex.Length]
            });
            rank++;
        }
        HasTopApplications = TopApplications.Count > 0;

        // Theme-aware chart styling
        var themeChanged = !string.Equals(_lastChartTheme, theme.Key, StringComparison.Ordinal);
        _lastChartTheme = theme.Key;

        var labelPaint = new SolidColorPaint(theme.ChartLabel);
        var gridPaint = new SolidColorPaint(theme.ChartGrid) { StrokeThickness = 1 };

        if (themeChanged)
        {
            TooltipTextPaint = new SolidColorPaint(theme.ChartTooltipText);
            TooltipBackgroundPaint = new SolidColorPaint(theme.ChartTooltipBg);
        }

        // 1. Hourly Screen Time Distribution
        for (var h = 0; h < 24; h++)
        {
            UpdateCollectionSlot(_hourlyActiveValues, h, overview.HourlyDistribution[h].ActiveMinutes);
            UpdateCollectionSlot(_hourlyIdleValues, h, overview.HourlyDistribution[h].IdleMinutes);
        }

        if (!_hourlyInitialized || themeChanged)
        {
            _hourlyInitialized = true;
            var hourlyLabels = Enumerable.Range(0, 24).Select(h => h % 3 == 0 ? $"{h:00}h" : string.Empty).ToArray();
            HourlySeries =
            [
                new StackedColumnSeries<double>
                {
                    Name = "Active (min)",
                    Values = _hourlyActiveValues,
                    Fill = new SolidColorPaint(theme.ChartPrimary),
                    MaxBarWidth = 14,
                    Rx = 3,
                    Ry = 3
                },
                new StackedColumnSeries<double>
                {
                    Name = "Idle (min)",
                    Values = _hourlyIdleValues,
                    Fill = new SolidColorPaint(theme.ChartIdle),
                    MaxBarWidth = 14,
                    Rx = 3,
                    Ry = 3
                }
            ];
            HourlyXAxes =
            [
                new Axis
                {
                    Labels = hourlyLabels,
                    LabelsPaint = labelPaint,
                    TextSize = 11,
                    ForceStepToMin = true,
                    MinStep = 1
                }
            ];
            HourlyYAxes =
            [
                new Axis
                {
                    MinLimit = 0,
                    MaxLimit = 60,
                    LabelsPaint = labelPaint,
                    SeparatorsPaint = gridPaint,
                    TextSize = 11,
                    Labeler = v => $"{v:0}m"
                }
            ];
        }

        // 2. Application Usage Breakdown (Centered Donut + Rich Custom Percentage Legend)
        var pieList = new List<ISeries>();
        BreakdownLegend.Clear();
        var top5 = overview.TopApplications.Take(5).ToList();
        for (var i = 0; i < top5.Count; i++)
        {
            var app = top5[i];
            var mins = Math.Round(app.TotalDuration.TotalMinutes, 1);
            var c = seriesColors[i % seriesColors.Length];
            var hex = seriesHex[i % seriesHex.Length];

            pieList.Add(new PieSeries<double>
            {
                Name = app.DisplayName,
                Values = [Math.Max(0.1, mins)],
                InnerRadius = 56,
                Fill = new SolidColorPaint(c),
                ToolTipLabelFormatter = _ => $"{app.DisplayName}: {AnalyticsService.FormatDuration(app.TotalDuration)} ({app.PercentageOfActive:0.0}%)"
            });

            BreakdownLegend.Add(new BreakdownLegendItemVm
            {
                Name = app.DisplayName,
                ShareText = $"{app.PercentageOfActive:0.0}%",
                DurationText = AnalyticsService.FormatDuration(app.TotalDuration),
                ColorHex = hex
            });
        }

        var remainderSecs = overview.TopApplications.Skip(5).Sum(a => a.TotalDuration.TotalSeconds);
        if (remainderSecs >= 6)
        {
            var remSpan = TimeSpan.FromSeconds(remainderSecs);
            var remPct = overview.ActiveTime.TotalSeconds > 0
                ? Math.Round(remainderSecs / overview.ActiveTime.TotalSeconds * 100.0, 1)
                : 0;
            pieList.Add(new PieSeries<double>
            {
                Name = "Other",
                Values = [Math.Round(remSpan.TotalMinutes, 1)],
                InnerRadius = 56,
                Fill = new SolidColorPaint(seriesColors[6])
            });
            BreakdownLegend.Add(new BreakdownLegendItemVm
            {
                Name = "Other",
                ShareText = $"{remPct:0.0}%",
                DurationText = AnalyticsService.FormatDuration(remSpan),
                ColorHex = seriesHex[6]
            });
        }

        if (pieList.Count == 0)
        {
            pieList.Add(new PieSeries<double>
            {
                Name = "No usage yet",
                Values = [1],
                InnerRadius = 56,
                Fill = new SolidColorPaint(theme.ChartGrid)
            });
            BreakdownLegend.Add(new BreakdownLegendItemVm
            {
                Name = "No active usage yet",
                ShareText = "0%",
                DurationText = "0m",
                ColorHex = theme.StatusMutedHex
            });
        }
        BreakdownSeries = pieList.ToArray();

        // 3. Daily Screen Time Trend
        var rebuildTrendAxes = _lastTrendDays != SelectedTrendDays || TrendXAxes.Length == 0 || themeChanged;
        _lastTrendDays = SelectedTrendDays;

        TrendSeries =
        [
            new LineSeries<double>
            {
                Name = "Active (hrs)",
                Values = trend.Select(t => t.ActiveHours).ToArray(),
                Stroke = new SolidColorPaint(theme.ChartSecondary) { StrokeThickness = 3 },
                Fill = new SolidColorPaint(theme.ChartSecondary.WithAlpha(38)),
                GeometrySize = SelectedTrendDays <= 14 ? 7 : 0,
                GeometryFill = new SolidColorPaint(theme.ChartSecondary),
                GeometryStroke = new SolidColorPaint(theme.ChartCardBg) { StrokeThickness = 2 },
                LineSmoothness = 0.35
            },
            new LineSeries<double>
            {
                Name = "Idle (hrs)",
                Values = trend.Select(t => t.IdleHours).ToArray(),
                Stroke = new SolidColorPaint(theme.ChartIdle) { StrokeThickness = 2 },
                Fill = null,
                GeometrySize = 0,
                LineSmoothness = 0.35
            }
        ];

        TrendXAxes =
        [
            new Axis
            {
                Labels = trend.Select(t => t.Label).ToArray(),
                LabelsPaint = labelPaint,
                TextSize = 11
            }
        ];
        if (rebuildTrendAxes)
        {
            TrendYAxes =
            [
                new Axis
                {
                    MinLimit = 0,
                    LabelsPaint = labelPaint,
                    SeparatorsPaint = gridPaint,
                    TextSize = 11,
                    Labeler = v => $"{v:0.#}h"
                }
            ];
        }

        if (dailyGoal is not null && dailyGoal.Goal.DailyLimitMinutes > 0)
        {
            var goalHrs = dailyGoal.Goal.DailyLimitMinutes / 60.0;
            var dangerColor = SKColor.Parse(theme.StatusDangerHex);
            TrendSections =
            [
                new RectangularSection
                {
                    Yi = goalHrs,
                    Yj = goalHrs,
                    Stroke = new SolidColorPaint(dangerColor)
                    {
                        StrokeThickness = 1.5f,
                        PathEffect = new DashEffect([6, 4])
                    }
                }
            ];
        }
        else
        {
            TrendSections = [];
        }

        // 4. Weekly Comparison
        var sign = weekly.PercentChange > 0 ? "+" : string.Empty;
        WeeklyDeltaBadge = $"{sign}{weekly.PercentChange:0.0}% vs prior week";
        WeeklySummarySubtitle = $"Selected week: {AnalyticsService.FormatDuration(weekly.CurrentWeekTotal)} · Prior: {AnalyticsService.FormatDuration(weekly.PreviousWeekTotal)}";

        for (var i = 0; i < 7 && i < weekly.Days.Count; i++)
        {
            UpdateCollectionSlot(_weeklyCurrentValues, i, weekly.Days[i].CurrentWeekHours);
            UpdateCollectionSlot(_weeklyPreviousValues, i, weekly.Days[i].PreviousWeekHours);
        }

        if (!_weeklyInitialized || themeChanged)
        {
            _weeklyInitialized = true;
            WeeklySeries =
            [
                new ColumnSeries<double>
                {
                    Name = "Selected Week",
                    Values = _weeklyCurrentValues,
                    Fill = new SolidColorPaint(theme.ChartActive),
                    MaxBarWidth = 14,
                    Rx = 3,
                    Ry = 3
                },
                new ColumnSeries<double>
                {
                    Name = "Prior Week",
                    Values = _weeklyPreviousValues,
                    Fill = new SolidColorPaint(theme.ChartLabel.WithAlpha(155)),
                    MaxBarWidth = 14,
                    Rx = 3,
                    Ry = 3
                }
            ];
            WeeklyXAxes =
            [
                new Axis
                {
                    Labels = weekly.Days.Select(d => d.DayLabel).ToArray(),
                    LabelsPaint = labelPaint,
                    TextSize = 11
                }
            ];
            WeeklyYAxes =
            [
                new Axis
                {
                    MinLimit = 0,
                    LabelsPaint = labelPaint,
                    SeparatorsPaint = gridPaint,
                    TextSize = 11,
                    Labeler = v => $"{v:0.#}h"
                }
            ];
        }
    }

    private static void UpdateCollectionSlot(ObservableCollection<double> collection, int index, double value)
    {
        if (Math.Abs(collection[index] - value) > 0.001)
        {
            collection[index] = value;
        }
    }
}
