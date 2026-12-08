using ScreenTime.Core.Data;
using ScreenTime.Core.Models;

namespace ScreenTime.Core.Services;

public sealed class GoalService
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;
    private readonly object _alertSync = new();
    private DateOnly? _notifiedDate;
    private HashSet<string> _notifiedKeys = new(StringComparer.Ordinal);

    public event EventHandler<GoalAlertEventArgs>? GoalAlertTriggered;

    public GoalService(ScreenTimeRepository repository, AnalyticsService analytics)
    {
        _repository = repository;
        _analytics = analytics;
    }

    public void ResetAlertState()
    {
        lock (_alertSync)
        {
            _notifiedDate = null;
            _notifiedKeys.Clear();
        }
    }

    public List<GoalProgress> GetGoalProgressForDate(DateOnly date, DailyOverview? existingOverview = null)
    {
        var goals = _repository.GetGoals();
        var overview = existingOverview ?? _analytics.GetDailyOverview(date);
        var appUsageMap = overview.TopApplications.ToDictionary(a => a.ApplicationId, a => a.TotalDuration);

        var result = new List<GoalProgress>(goals.Count);
        foreach (var goal in goals)
        {
            var used = goal.GoalType == GoalType.DailyTotal
                ? overview.ActiveTime
                : (goal.ApplicationId.HasValue && appUsageMap.TryGetValue(goal.ApplicationId.Value, out var dur)
                    ? dur
                    : TimeSpan.Zero);

            result.Add(new GoalProgress
            {
                Goal = goal,
                UsedToday = used
            });
        }

        return result;
    }

    public (int DaysMet, int TotalTrackedDays) GetWeeklyGoalCompliance(DateOnly endDate)
    {
        var dailyGoal = _repository.GetGoals().FirstOrDefault(g => g.GoalType == GoalType.DailyTotal && g.IsEnabled);
        if (dailyGoal is null)
        {
            return (0, 0);
        }

        var trend = _analytics.GetDailyTrend(endDate, 7);
        var limit = TimeSpan.FromMinutes(dailyGoal.DailyLimitMinutes);
        var trackedDays = trend.Where(t => t.ActiveTime.TotalMinutes >= 1).ToList();
        var met = trackedDays.Count(t => t.ActiveTime <= limit);
        return (met, trackedDays.Count);
    }

    public void EvaluateAlerts(DateOnly today, bool notificationsEnabled)
    {
        if (!notificationsEnabled)
        {
            return;
        }

        var progressList = GetGoalProgressForDate(today);
        var alertsToRaise = new List<GoalAlertEventArgs>();

        lock (_alertSync)
        {
            if (_notifiedDate != today)
            {
                _notifiedKeys = _repository.LoadNotifiedGoalKeysForDate(today);
                _notifiedDate = today;
            }

            bool addedAny = false;
            foreach (var item in progressList)
            {
                if (!item.Goal.IsEnabled || item.Goal.DailyLimitMinutes <= 0)
                {
                    continue;
                }

                var targetLabel = item.Goal.GoalType == GoalType.DailyTotal
                    ? "Daily Screen Time"
                    : (item.Goal.ApplicationDisplayName ?? item.Goal.ExecutableName ?? "Application");

                if (item.IsExceeded && item.Goal.NotifyOnExceeded)
                {
                    var key = $"{today:yyyy-MM-dd}:{item.Goal.Id}:exceeded";
                    if (_notifiedKeys.Add(key))
                    {
                        addedAny = true;
                        alertsToRaise.Add(new GoalAlertEventArgs
                        {
                            Goal = item.Goal,
                            UsedToday = item.UsedToday,
                            IsExceeded = true,
                            Title = $"{targetLabel} limit reached",
                            Message = $"You've used {AnalyticsService.FormatDuration(item.UsedToday)} today (limit: {AnalyticsService.FormatDuration(item.Limit)})."
                        });
                    }
                }
                else if (item.IsWarning && item.Goal.NotifyOnWarning)
                {
                    var key = $"{today:yyyy-MM-dd}:{item.Goal.Id}:warning";
                    if (_notifiedKeys.Add(key))
                    {
                        addedAny = true;
                        alertsToRaise.Add(new GoalAlertEventArgs
                        {
                            Goal = item.Goal,
                            UsedToday = item.UsedToday,
                            IsExceeded = false,
                            Title = $"Approaching {targetLabel} limit",
                            Message = $"You're at {item.PercentUsed:0}% ({AnalyticsService.FormatDuration(item.UsedToday)} of {AnalyticsService.FormatDuration(item.Limit)})."
                        });
                    }
                }
            }

            if (addedAny)
            {
                _repository.SaveNotifiedGoalKeysForDate(today, _notifiedKeys);
            }
        }

        foreach (var alert in alertsToRaise)
        {
            GoalAlertTriggered?.Invoke(this, alert);
        }
    }
}
