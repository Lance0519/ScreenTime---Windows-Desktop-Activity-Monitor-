using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Win32;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using SkiaSharp;

namespace ScreenTime.App.ViewModels;

public partial class ReportsViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly ExportService _exportService;
    private readonly Action<string>? _notifyToast;

    [ObservableProperty] private int _selectedPeriodIndex; // 0=Daily, 1=Weekly, 2=Monthly
    [ObservableProperty] private DateTime _anchorDate = DateTime.Today;
    [ObservableProperty] private bool _isViewingCurrentPeriod = true;
    [ObservableProperty] private string _periodRangeLabel = string.Empty;
    [ObservableProperty] private string _totalActiveDisplay = "0m";
    [ObservableProperty] private string _totalIdleDisplay = "0m";
    [ObservableProperty] private string _dailyAverageDisplay = "0m";
    [ObservableProperty] private string _topAppDisplay = "—";
    [ObservableProperty] private string _exportStatusMessage = string.Empty;
    [ObservableProperty] private bool _hasPeriodApps;
    [ObservableProperty] private bool _hasSystemSessions;

    [ObservableProperty] private ISeries[] _reportSeries = [];
    [ObservableProperty] private Axis[] _reportXAxes = [];
    [ObservableProperty] private Axis[] _reportYAxes = [];
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipTextPaint = new SolidColorPaint(new SKColor(241, 245, 249));
    [ObservableProperty] private LiveChartsCore.Painting.Paint _tooltipBackgroundPaint = new SolidColorPaint(new SKColor(15, 23, 42, 242));

    public ObservableCollection<AppUsageRowVm> PeriodTopApps { get; } = new();
    public ObservableCollection<SystemSessionRowVm> SystemSessions { get; } = new();

    public ReportsViewModel(
        ScreenTimeRepository repository,
        AnalyticsService analytics,
        ExportService exportService,
        Action<string>? notifyToast = null)
    {
        _repository = repository;
        _analytics = analytics;
        _exportService = exportService;
        _notifyToast = notifyToast;
    }

    partial void OnSelectedPeriodIndexChanged(int value) => Refresh();
    partial void OnAnchorDateChanged(DateTime value) => Refresh();

    [RelayCommand]
    private void SetPeriod(object? param)
    {
        if (param is string s && int.TryParse(s, out var idx))
        {
            SelectedPeriodIndex = idx;
        }
    }

    [RelayCommand]
    private void ShiftPeriod(object? param)
    {
        if (param is not string s || !int.TryParse(s, out var dir)) return;
        var next = SelectedPeriodIndex switch
        {
            0 => AnchorDate.AddDays(dir),
            1 => AnchorDate.AddDays(dir * 7),
            _ => AnchorDate.AddMonths(dir)
        };
        if (next > DateTime.Today)
        {
            next = DateTime.Today;
        }
        AnchorDate = next;
    }

    [RelayCommand]
    private void JumpToCurrent()
    {
        AnchorDate = DateTime.Today;
        Refresh();
    }

    [RelayCommand]
    private void ExportSummaryCsv()
    {
        var (start, end) = GetCurrentRange();
        var dialog = new SaveFileDialog
        {
            Title = "Export Application Usage Summary",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"ScreenTime_Summary_{start:yyyyMMdd}_{end:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog() == true)
        {
            _exportService.ExportApplicationSummaryCsv(dialog.FileName, start, end);
            ExportStatusMessage = $"Exported summary to {System.IO.Path.GetFileName(dialog.FileName)}";
            _notifyToast?.Invoke(ExportStatusMessage);
        }
    }

    [RelayCommand]
    private void ExportRawCsv()
    {
        var (start, end) = GetCurrentRange();
        var dialog = new SaveFileDialog
        {
            Title = "Export Raw Activity Log",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"ScreenTime_ActivityLog_{start:yyyyMMdd}_{end:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog() == true)
        {
            _exportService.ExportRawActivityCsv(dialog.FileName, start, end);
            ExportStatusMessage = $"Exported activity log to {System.IO.Path.GetFileName(dialog.FileName)}";
            _notifyToast?.Invoke(ExportStatusMessage);
        }
    }

    public void Refresh()
    {
        var (start, end) = GetCurrentRange();
        var today = DateOnly.FromDateTime(DateTime.Today);
        IsViewingCurrentPeriod = today >= start && today <= end;
        PeriodRangeLabel = SelectedPeriodIndex switch
        {
            0 => start.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture),
            1 => $"{start:MMM d} – {end:MMM d, yyyy}",
            _ => start.ToString("MMMM yyyy", CultureInfo.InvariantCulture)
        };

        var theme = ThemeManager.Current;
        var labelPaint = new SolidColorPaint(theme.ChartLabel);
        var gridPaint = new SolidColorPaint(theme.ChartGrid) { StrokeThickness = 1 };
        TooltipTextPaint = new SolidColorPaint(theme.ChartTooltipText);
        TooltipBackgroundPaint = new SolidColorPaint(theme.ChartTooltipBg);

        if (SelectedPeriodIndex == 0)
        {
            var daily = _analytics.GetDailyOverview(start);
            TotalActiveDisplay = AnalyticsService.FormatDuration(daily.ActiveTime);
            TotalIdleDisplay = AnalyticsService.FormatDuration(daily.IdleTime);
            DailyAverageDisplay = daily.FirstActivityLocal.HasValue
                ? $"{daily.FirstActivityLocal:HH:mm} - {daily.LastActivityLocal:HH:mm}"
                : "No activity";
            TopAppDisplay = daily.MostUsedApplication?.DisplayName ?? "—";

            ReportSeries =
            [
                new StackedColumnSeries<double>
                {
                    Name = "Active (min)",
                    Values = daily.HourlyDistribution.Select(h => h.ActiveMinutes).ToArray(),
                    Fill = new SolidColorPaint(theme.ChartPrimary),
                    MaxBarWidth = 18,
                    Rx = 3,
                    Ry = 3
                },
                new StackedColumnSeries<double>
                {
                    Name = "Idle (min)",
                    Values = daily.HourlyDistribution.Select(h => h.IdleMinutes).ToArray(),
                    Fill = new SolidColorPaint(theme.ChartIdle),
                    MaxBarWidth = 18,
                    Rx = 3,
                    Ry = 3
                }
            ];
            ReportXAxes = [new Axis { Labels = daily.HourlyDistribution.Select(h => $"{h.Hour:00}:00").ToArray(), LabelsPaint = labelPaint, TextSize = 11 }];
            ReportYAxes = [new Axis { MinLimit = 0, MaxLimit = 60, LabelsPaint = labelPaint, SeparatorsPaint = gridPaint, TextSize = 11, Labeler = v => $"{v:0}m" }];
        }
        else
        {
            var dayCount = end.DayNumber - start.DayNumber + 1;
            var trend = _analytics.GetDailyTrend(end, dayCount);
            var totalActive = TimeSpan.FromSeconds(trend.Sum(t => t.ActiveTime.TotalSeconds));
            var totalIdle = TimeSpan.FromSeconds(trend.Sum(t => t.IdleTime.TotalSeconds));
            var activeDays = Math.Max(1, trend.Count(t => t.ActiveTime.TotalMinutes >= 1));

            TotalActiveDisplay = AnalyticsService.FormatDuration(totalActive);
            TotalIdleDisplay = AnalyticsService.FormatDuration(totalIdle);
            DailyAverageDisplay = AnalyticsService.FormatDuration(TimeSpan.FromSeconds(totalActive.TotalSeconds / activeDays));

            ReportSeries =
            [
                new StackedColumnSeries<double>
                {
                    Name = "Active (hrs)",
                    Values = trend.Select(t => t.ActiveHours).ToArray(),
                    Fill = new SolidColorPaint(theme.ChartPrimary),
                    MaxBarWidth = dayCount <= 7 ? 28 : 14,
                    Rx = 3,
                    Ry = 3
                },
                new StackedColumnSeries<double>
                {
                    Name = "Idle (hrs)",
                    Values = trend.Select(t => t.IdleHours).ToArray(),
                    Fill = new SolidColorPaint(theme.ChartIdle),
                    MaxBarWidth = dayCount <= 7 ? 28 : 14,
                    Rx = 3,
                    Ry = 3
                }
            ];
            ReportXAxes =
            [
                new Axis
                {
                    Labels = trend.Select(t => dayCount <= 7 ? t.Date.ToString("ddd d") : t.Date.Day.ToString()).ToArray(),
                    LabelsPaint = labelPaint,
                    TextSize = 11
                }
            ];
            ReportYAxes =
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

        // Top applications for period
        var apps = _analytics.GetApplicationUsageRange(start, end);
        if (SelectedPeriodIndex != 0)
        {
            TopAppDisplay = apps.FirstOrDefault()?.DisplayName ?? "—";
        }

        PeriodTopApps.Clear();
        int rank = 1;
        foreach (var app in apps.Take(15))
        {
            PeriodTopApps.Add(new AppUsageRowVm
            {
                ApplicationId = app.ApplicationId,
                Rank = rank++,
                DisplayName = app.DisplayName,
                ExecutableName = app.ExecutableName,
                ExecutablePath = app.ExecutablePath,
                Category = app.Category,
                TotalDuration = app.TotalDuration,
                SessionCount = app.SessionCount,
                Percentage = app.PercentageOfActive,
                ActiveDaysCount = app.ActiveDaysCount,
                FirstUsedDisplay = app.FirstUsedLocal?.ToString("MMM d, HH:mm") ?? "—",
                LastUsedDisplay = app.LastUsedLocal?.ToString("MMM d, HH:mm") ?? "—"
            });
        }
        HasPeriodApps = PeriodTopApps.Count > 0;

        // Computer startup / shutdown / lock / sleep sessions
        var sessions = _repository.GetSystemSessions(start, end);
        SystemSessions.Clear();
        foreach (var s in sessions.Take(30))
        {
            var localStart = s.StartUtc.ToLocalTime();
            var localEnd = s.EndUtc?.ToLocalTime();
            SystemSessions.Add(new SystemSessionRowVm
            {
                KindLabel = s.Kind switch
                {
                    SystemSessionKind.Awake => "Computer Active",
                    SystemSessionKind.Locked => "Screen Locked",
                    SystemSessionKind.Sleeping => "Sleep / Hibernation",
                    _ => s.Kind.ToString()
                },
                StartReason = s.StartReason,
                EndReason = s.EndReason ?? "In progress",
                StartLocalDisplay = localStart.ToString("MMM d, HH:mm:ss"),
                EndLocalDisplay = localEnd.HasValue ? localEnd.Value.ToString("MMM d, HH:mm:ss") : "Now",
                DurationDisplay = AnalyticsService.FormatDuration(s.Duration),
                BadgeColorHex = s.Kind switch
                {
                    SystemSessionKind.Awake => theme.StatusGoodHex,
                    SystemSessionKind.Locked => theme.StatusWarnHex,
                    SystemSessionKind.Sleeping => theme.StatusMutedHex,
                    _ => theme.StatusMutedHex
                }
            });
        }
        HasSystemSessions = SystemSessions.Count > 0;
    }

    private (DateOnly Start, DateOnly End) GetCurrentRange()
    {
        var anchor = DateOnly.FromDateTime(AnchorDate);
        return SelectedPeriodIndex switch
        {
            0 => (anchor, anchor),
            1 => GetIsoWeekRange(anchor),
            _ => (new DateOnly(anchor.Year, anchor.Month, 1),
                  new DateOnly(anchor.Year, anchor.Month, DateTime.DaysInMonth(anchor.Year, anchor.Month)))
        };
    }

    private static (DateOnly Start, DateOnly End) GetIsoWeekRange(DateOnly anchor)
    {
        var offset = ((int)anchor.DayOfWeek + 6) % 7;
        var start = anchor.AddDays(-offset);
        return (start, start.AddDays(6));
    }
}
