using System.Collections.ObjectModel;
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

public partial class DashboardViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly GoalService _goalService;
    private readonly Action<long>? _onSelectApp;
    private readonly Action? _onOpenGoals;

    private string _lastChartTheme = string.Empty;
    private int _lastTrendDays = -1;
    private bool _hourlyInitialized;
    private bool _weeklyInitialized;

    private readonly ObservableCollection<double> _hourlyActiveValues = new(new double[24]);
    private readonly ObservableCollection<double> _hourlyIdleValues = new(new double[24]);
    private readonly ObservableCollection<double> _weeklyCurrentValues = new(new double[7]);
    private readonly ObservableCollection<double> _weeklyPreviousValues = new(new double[7]);

    private static readonly SKColor[] Palette =
    [
        new(99, 102, 241),   // Indigo
        new(56, 189, 248),   // Sky
        new(16, 185, 129),   // Emerald
        new(168, 85, 247),   // Purple
        new(245, 158, 11),   // Amber
        new(244, 63, 94),    // Rose
        new(100, 116, 139)   // Slate (Other)
    ];

    private static readonly string[] PaletteHex =
    [
        "#6366F1", "#38BDF8", "#10B981", "#A855F7", "#F59E0B", "#F43F5E", "#64748B"
    ];

    [ObservableProperty] private string _todayTotalDisplay = "0m";
    [ObservableProperty] private string _todayTotalSubtitle = "Active + Idle today";
    [ObservableProperty] private string _activeTimeDisplay = "0m";
    [ObservableProperty] private string _activeTimeSubtitle = "No activity recorded yet";
    [ObservableProperty] private string _idleTimeDisplay = "0m";
    [ObservableProperty] private string _idleTimeSubtitle = "Idle threshold: 5m";
    [ObservableProperty] private string _mostUsedAppName = "—";
    [ObservableProperty] private string _mostUsedAppSubtitle = "Waiting for activity";
    [ObservableProperty] private string _appsUsedCountDisplay = "0";
    [ObservableProperty] private string _appsUsedSubtitle = "Tracked today";
    [ObservableProperty] private string _focusRatioText = "0% active";

    // Daily goal quick-strip on Dashboard
    [ObservableProperty] private bool _hasDailyGoal;
    [ObservableProperty] private string _dailyGoalTitle = "Daily Screen Time Target";
    [ObservableProperty] private string _dailyGoalSummary = "Set a daily target in Goals to track your screen time budget.";
    [ObservableProperty] private double _dailyGoalPercent;
    [ObservableProperty] private string _dailyGoalBadgeText = "Not Set";
    [ObservableProperty] private string _dailyGoalBarColor = "#10B981";

    [ObservableProperty] private string _weeklyDeltaBadge = "0% vs last week";
    [ObservableProperty] private string _weeklySummarySubtitle = "This week vs last week";
    [ObservableProperty] private int _selectedTrendDays = 7;
    [ObservableProperty] private bool _hasTopApplications;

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

    [ObservableProperty] private LiveChartsCore.Painting.Paint _legendTextPaint = new SolidColorPaint(new SKColor(226, 232, 240));
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipTextPaint = new SolidColorPaint(new SKColor(241, 245, 249));
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipBackgroundPaint = new SolidColorPaint(new SKColor(15, 23, 42, 242));

    public ObservableCollection<AppUsageRowVm> TopApplications { get; } = new();

    public DashboardViewModel(
        ScreenTimeRepository repository,
        AnalyticsService analytics,
        GoalService goalService,
        Action<long>? onSelectApp = null,
        Action? onOpenGoals = null)
    {
        _repository = repository;
        _analytics = analytics;
        _goalService = goalService;
        _onSelectApp = onSelectApp;
        _onOpenGoals = onOpenGoals;
    }

    partial void OnSelectedTrendDaysChanged(int value)
    {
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
    private void OpenGoals()
    {
        _onOpenGoals?.Invoke();
    }

    public void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var settings = _repository.LoadSettings();
        var overview = _analytics.GetDailyOverview(today);
        var trend = _analytics.GetDailyTrend(today, SelectedTrendDays);
        var weekly = _analytics.GetWeeklyComparison(today);
        var goals = _goalService.GetGoalProgressForDate(today);
        var dailyGoal = goals.FirstOrDefault(g => g.Goal.GoalType == GoalType.DailyTotal && g.Goal.IsEnabled);

        // Overview Cards
        TodayTotalDisplay = AnalyticsService.FormatDuration(overview.TotalScreenTime);
        TodayTotalSubtitle = overview.ActiveSessionCount == 1
            ? "1 active session today"
            : $"{overview.ActiveSessionCount} active sessions today";

        ActiveTimeDisplay = AnalyticsService.FormatDuration(overview.ActiveTime);
        ActiveTimeSubtitle = overview.FirstActivityLocal.HasValue
            ? $"First {overview.FirstActivityLocal:HH:mm} · Last {overview.LastActivityLocal:HH:mm}"
            : "Tracking automatically in background";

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
            DailyGoalBarColor = dailyGoal.IsExceeded ? "#F43F5E" : dailyGoal.IsWarning ? "#F59E0B" : "#10B981";
            DailyGoalSummary = dailyGoal.IsExceeded
                ? $"{AnalyticsService.FormatDuration(dailyGoal.UsedToday)} used today (over {AnalyticsService.FormatDuration(dailyGoal.Limit)} daily target, {dailyGoal.PercentUsed:0}%)"
                : $"{AnalyticsService.FormatDuration(dailyGoal.UsedToday)} of {AnalyticsService.FormatDuration(dailyGoal.Limit)} used today ({AnalyticsService.FormatDuration(dailyGoal.Remaining)} remaining)";
        }
        else
        {
            HasDailyGoal = false;
            DailyGoalPercent = 0;
            DailyGoalBadgeText = "No Target";
            DailyGoalBarColor = ThemeManager.Current.PreviewAccentHex;
            DailyGoalSummary = "Set a daily target in Goals to track your screen time limit.";
        }

        // Top applications ranking list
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
                TotalDuration = app.TotalDuration,
                SessionCount = app.SessionCount,
                Percentage = app.PercentageOfActive,
                FirstUsedDisplay = app.FirstUsedLocal?.ToString("HH:mm") ?? "—",
                LastUsedDisplay = app.LastUsedLocal?.ToString("HH:mm") ?? "—",
                AccentHex = PaletteHex[(rank - 1) % PaletteHex.Length]
            });
            rank++;
        }
        HasTopApplications = TopApplications.Count > 0;

        // Theme-aware chart styling
        var theme = ThemeManager.Current;
        var themeChanged = !string.Equals(_lastChartTheme, theme.Key, StringComparison.Ordinal);
        _lastChartTheme = theme.Key;

        var labelPaint = new SolidColorPaint(theme.ChartLabel);
        var gridPaint = new SolidColorPaint(theme.ChartGrid) { StrokeThickness = 1 };

        if (themeChanged)
        {
            LegendTextPaint = new SolidColorPaint(theme.ChartLegend);
            TooltipTextPaint = new SolidColorPaint(theme.ChartTooltipText);
            TooltipBackgroundPaint = new SolidColorPaint(theme.ChartTooltipBg);
        }

        // 1. Hourly Screen Time Distribution (in-place value update -> zero flicker!)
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

        // 2. Application Usage Breakdown (Donut Chart)
        var pieList = new List<ISeries>();
        var top6 = overview.TopApplications.Take(6).ToList();
        for (var i = 0; i < top6.Count; i++)
        {
            var app = top6[i];
            var mins = Math.Round(app.TotalDuration.TotalMinutes, 1);
            var shortName = app.DisplayName.Length > 18 ? app.DisplayName[..17] + "…" : app.DisplayName;
            pieList.Add(new PieSeries<double>
            {
                Name = shortName,
                Values = [Math.Max(0.1, mins)],
                InnerRadius = 48,
                Fill = new SolidColorPaint(Palette[i % Palette.Length]),
                ToolTipLabelFormatter = _ => $"{app.DisplayName}: {AnalyticsService.FormatDuration(app.TotalDuration)} ({app.PercentageOfActive:0.0}%)"
            });
        }

        var remainder = overview.TopApplications.Skip(6).Sum(a => a.TotalDuration.TotalMinutes);
        if (remainder >= 0.1)
        {
            pieList.Add(new PieSeries<double>
            {
                Name = "Other",
                Values = [Math.Round(remainder, 1)],
                InnerRadius = 48,
                Fill = new SolidColorPaint(Palette[6])
            });
        }

        if (pieList.Count == 0)
        {
            pieList.Add(new PieSeries<double>
            {
                Name = "No usage yet",
                Values = [1],
                InnerRadius = 48,
                Fill = new SolidColorPaint(theme.ChartGrid)
            });
        }
        BreakdownSeries = pieList.ToArray();

        // 3. Daily Screen Time Trend
        var rebuildTrendAxes = themeChanged || _lastTrendDays != SelectedTrendDays;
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

        if (rebuildTrendAxes || TrendXAxes.Length == 0)
        {
            TrendXAxes =
            [
                new Axis
                {
                    Labels = trend.Select(t => t.Label).ToArray(),
                    LabelsPaint = labelPaint,
                    TextSize = 11
                }
            ];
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
            TrendSections =
            [
                new RectangularSection
                {
                    Yi = goalHrs,
                    Yj = goalHrs,
                    Stroke = new SolidColorPaint(new SKColor(244, 63, 94))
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

        // 4. Weekly Comparison (in-place value update -> zero flicker!)
        var sign = weekly.PercentChange > 0 ? "+" : string.Empty;
        WeeklyDeltaBadge = $"{sign}{weekly.PercentChange:0.0}% vs last week";
        WeeklySummarySubtitle = $"This week: {AnalyticsService.FormatDuration(weekly.CurrentWeekTotal)} · Last week: {AnalyticsService.FormatDuration(weekly.PreviousWeekTotal)}";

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
                    Name = "This Week",
                    Values = _weeklyCurrentValues,
                    Fill = new SolidColorPaint(theme.ChartActive),
                    MaxBarWidth = 14,
                    Rx = 3,
                    Ry = 3
                },
                new ColumnSeries<double>
                {
                    Name = "Last Week",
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
