using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;

namespace ScreenTime.App.ViewModels;

public partial class GoalsViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly GoalService _goalService;
    private readonly Action<string>? _notifyToast;

    // Daily total screen time target
    [ObservableProperty] private bool _dailyGoalEnabled = true;
    [ObservableProperty] private int _dailyGoalHours = 6;
    [ObservableProperty] private int _dailyGoalMinutes;
    [ObservableProperty] private bool _dailyNotifyWarning = true;
    [ObservableProperty] private bool _dailyNotifyExceeded = true;
    [ObservableProperty] private GoalProgressRowVm? _dailyGoalProgress;
    [ObservableProperty] private string _weeklyComplianceText = "Set a daily goal to track your 7-day consistency";

    // Add application-specific limit form
    [ObservableProperty] private ApplicationInfo? _selectedApplicationForLimit;
    [ObservableProperty] private int _appLimitHours = 1;
    [ObservableProperty] private int _appLimitMinutes = 30;
    [ObservableProperty] private string _statusBanner = string.Empty;
    [ObservableProperty] private bool _hasApplicationLimits;

    public ObservableCollection<ApplicationInfo> AvailableApplications { get; } = new();
    public ObservableCollection<GoalProgressRowVm> ApplicationLimits { get; } = new();

    public GoalsViewModel(ScreenTimeRepository repository, GoalService goalService, Action<string>? notifyToast = null)
    {
        _repository = repository;
        _goalService = goalService;
        _notifyToast = notifyToast;
    }

    [RelayCommand]
    private void ApplyDailyPreset(object? param)
    {
        if (param is not string s || !int.TryParse(s, out var totalMinutes)) return;
        DailyGoalEnabled = true;
        DailyGoalHours = totalMinutes / 60;
        DailyGoalMinutes = totalMinutes % 60;
    }

    [RelayCommand]
    private void ApplyAppPreset(object? param)
    {
        if (param is not string s || !int.TryParse(s, out var totalMinutes)) return;
        AppLimitHours = totalMinutes / 60;
        AppLimitMinutes = totalMinutes % 60;
    }

    [RelayCommand]
    private void SaveDailyGoal()
    {
        var totalMins = Math.Clamp(DailyGoalHours * 60 + DailyGoalMinutes, 15, 24 * 60);
        _repository.UpsertGoal(new ScreenTimeGoal
        {
            GoalType = GoalType.DailyTotal,
            DailyLimitMinutes = totalMins,
            IsEnabled = DailyGoalEnabled,
            NotifyOnWarning = DailyNotifyWarning,
            NotifyOnExceeded = DailyNotifyExceeded
        });

        var msg = $"Saved daily target ({AnalyticsService.FormatDuration(TimeSpan.FromMinutes(totalMins))})";
        StatusBanner = msg;
        _notifyToast?.Invoke(msg);
        Refresh();
    }

    [RelayCommand]
    private void AddApplicationLimit()
    {
        if (SelectedApplicationForLimit is null)
        {
            StatusBanner = "Select a tracked application first.";
            _notifyToast?.Invoke(StatusBanner);
            return;
        }

        var totalMins = Math.Clamp(AppLimitHours * 60 + AppLimitMinutes, 5, 24 * 60);
        _repository.UpsertGoal(new ScreenTimeGoal
        {
            GoalType = GoalType.ApplicationLimit,
            ApplicationId = SelectedApplicationForLimit.Id,
            DailyLimitMinutes = totalMins,
            IsEnabled = true,
            NotifyOnWarning = true,
            NotifyOnExceeded = true
        });

        var msg = $"Limit saved for {SelectedApplicationForLimit.DisplayName} ({AnalyticsService.FormatDuration(TimeSpan.FromMinutes(totalMins))})";
        StatusBanner = msg;
        _notifyToast?.Invoke(msg);
        Refresh();
    }

    [RelayCommand]
    private void ToggleGoalEnabled(object? param)
    {
        if (param is not GoalProgressRowVm row) return;
        _repository.UpsertGoal(new ScreenTimeGoal
        {
            Id = row.GoalId,
            GoalType = row.GoalType,
            ApplicationId = row.ApplicationId,
            DailyLimitMinutes = row.DailyLimitMinutes,
            IsEnabled = !row.IsEnabled,
            NotifyOnWarning = row.NotifyOnWarning,
            NotifyOnExceeded = row.NotifyOnExceeded
        });

        var msg = !row.IsEnabled ? $"Enabled limit for {row.Title}" : $"Paused limit for {row.Title}";
        StatusBanner = msg;
        _notifyToast?.Invoke(msg);
        Refresh();
    }

    [RelayCommand]
    private void DeleteGoal(object? param)
    {
        if (param is long id)
        {
            _repository.DeleteGoal(id);
            StatusBanner = "Removed application usage limit.";
            _notifyToast?.Invoke("Removed application limit");
            Refresh();
        }
    }

    public void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var apps = _repository.GetAllApplications(includeExcluded: false);
        var prevSelectedId = SelectedApplicationForLimit?.Id;

        AvailableApplications.Clear();
        foreach (var app in apps)
        {
            AvailableApplications.Add(app);
        }

        SelectedApplicationForLimit = prevSelectedId.HasValue
            ? AvailableApplications.FirstOrDefault(a => a.Id == prevSelectedId.Value) ?? AvailableApplications.FirstOrDefault()
            : AvailableApplications.FirstOrDefault();

        var progressList = _goalService.GetGoalProgressForDate(today);
        var daily = progressList.FirstOrDefault(p => p.Goal.GoalType == GoalType.DailyTotal);

        if (daily is not null)
        {
            DailyGoalEnabled = daily.Goal.IsEnabled;
            DailyGoalHours = daily.Goal.DailyLimitMinutes / 60;
            DailyGoalMinutes = daily.Goal.DailyLimitMinutes % 60;
            DailyNotifyWarning = daily.Goal.NotifyOnWarning;
            DailyNotifyExceeded = daily.Goal.NotifyOnExceeded;

            DailyGoalProgress = ToRowVm(daily, "Daily Screen Time Target", "Total active screen time across all apps");
        }
        else
        {
            DailyGoalProgress = null;
        }

        var (met, total) = _goalService.GetWeeklyGoalCompliance(today);
        WeeklyComplianceText = total > 0
            ? $"Within target on {met} of {total} tracked days this week"
            : "Start using your computer to track weekly goal compliance";

        ApplicationLimits.Clear();
        foreach (var p in progressList.Where(x => x.Goal.GoalType == GoalType.ApplicationLimit))
        {
            var title = p.Goal.ApplicationDisplayName ?? p.Goal.ExecutableName ?? "Application";
            var sub = p.Goal.ExecutableName ?? string.Empty;
            ApplicationLimits.Add(ToRowVm(p, title, sub));
        }
        HasApplicationLimits = ApplicationLimits.Count > 0;
    }

    private static GoalProgressRowVm ToRowVm(GoalProgress p, string title, string subtitle) => new()
    {
        GoalId = p.Goal.Id,
        ApplicationId = p.Goal.ApplicationId,
        GoalType = p.Goal.GoalType,
        Title = title,
        Subtitle = subtitle,
        UsedToday = p.UsedToday,
        Limit = p.Limit,
        Remaining = p.Remaining,
        PercentUsed = p.PercentUsed,
        ClampedPercent = p.ClampedPercent,
        IsEnabled = p.Goal.IsEnabled,
        IsWarning = p.IsWarning,
        IsExceeded = p.IsExceeded,
        NotifyOnWarning = p.Goal.NotifyOnWarning,
        NotifyOnExceeded = p.Goal.NotifyOnExceeded,
        DailyLimitMinutes = p.Goal.DailyLimitMinutes
    };
}
