namespace ScreenTime.Core.Models;

public sealed class DailyOverview
{
    public DateOnly Date { get; set; }
    public TimeSpan TotalScreenTime => ActiveTime + IdleTime;
    public TimeSpan ActiveTime { get; set; }
    public TimeSpan IdleTime { get; set; }
    public DateTime? FirstActivityLocal { get; set; }
    public DateTime? LastActivityLocal { get; set; }
    public int ActiveSessionCount { get; set; }
    public int ApplicationsUsedCount { get; set; }
    public ApplicationUsageSummary? MostUsedApplication { get; set; }
    public List<HourlyBucket> HourlyDistribution { get; set; } = new();
    public List<ApplicationUsageSummary> TopApplications { get; set; } = new();
    public List<CategoryUsageSummary> CategoryBreakdown { get; set; } = new();
}

public sealed class CategoryUsageSummary
{
    public string Category { get; set; } = "Other";
    public string ColorHex { get; set; } = "#94A3B8";
    public TimeSpan TotalDuration { get; set; }
    public double PercentageOfActive { get; set; }
    public int ApplicationCount { get; set; }
}

public sealed class HourlyBucket
{
    public int Hour { get; set; }
    public string Label => $"{Hour:00}:00";
    public TimeSpan ActiveTime { get; set; }
    public TimeSpan IdleTime { get; set; }
    public double ActiveMinutes => Math.Round(ActiveTime.TotalMinutes, 2);
    public double IdleMinutes => Math.Round(IdleTime.TotalMinutes, 2);
}

public sealed class ApplicationUsageSummary
{
    public long ApplicationId { get; set; }
    public string ExecutableName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public string Category { get; set; } = "Other";
    public string CategorySource { get; set; } = "Auto";
    public TimeSpan TotalDuration { get; set; }
    public int SessionCount { get; set; }
    public DateTime? FirstUsedLocal { get; set; }
    public DateTime? LastUsedLocal { get; set; }
    public double PercentageOfActive { get; set; }
    public int ActiveDaysCount { get; set; }
}

public sealed class DailyTrendPoint
{
    public DateOnly Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public TimeSpan ActiveTime { get; set; }
    public TimeSpan IdleTime { get; set; }
    public double ActiveHours => Math.Round(ActiveTime.TotalHours, 2);
    public double IdleHours => Math.Round(IdleTime.TotalHours, 2);
    public double TotalHours => Math.Round((ActiveTime + IdleTime).TotalHours, 2);
}

public sealed class WeeklyComparisonPoint
{
    public DayOfWeek DayOfWeek { get; set; }
    public string DayLabel { get; set; } = string.Empty;
    public TimeSpan CurrentWeekActive { get; set; }
    public TimeSpan PreviousWeekActive { get; set; }
    public double CurrentWeekHours => Math.Round(CurrentWeekActive.TotalHours, 2);
    public double PreviousWeekHours => Math.Round(PreviousWeekActive.TotalHours, 2);
}

public sealed class WeeklyComparisonSummary
{
    public TimeSpan CurrentWeekTotal { get; set; }
    public TimeSpan PreviousWeekTotal { get; set; }
    public double PercentChange { get; set; }
    public List<WeeklyComparisonPoint> Days { get; set; } = new();
}

public sealed class ApplicationDetailReport
{
    public ApplicationUsageSummary Summary { get; set; } = new();
    public TimeSpan DailyAverage { get; set; }
    public List<DailyTrendPoint> DailyHistory { get; set; } = new();
    public List<ActivityRecord> RecentSessions { get; set; } = new();
}

public sealed class DayComparisonItem
{
    public long ApplicationId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string ExecutableName { get; set; } = string.Empty;
    public TimeSpan DayADuration { get; set; }
    public TimeSpan DayBDuration { get; set; }
    public TimeSpan Delta => DayBDuration - DayADuration;
}

public sealed class GoalProgress
{
    public ScreenTimeGoal Goal { get; set; } = new();
    public TimeSpan UsedToday { get; set; }
    public TimeSpan Limit => TimeSpan.FromMinutes(Goal.DailyLimitMinutes);
    public TimeSpan Remaining => Limit > UsedToday ? Limit - UsedToday : TimeSpan.Zero;
    public double PercentUsed => Goal.DailyLimitMinutes > 0
        ? Math.Round(UsedToday.TotalMinutes / Goal.DailyLimitMinutes * 100.0, 1)
        : 0;
    public double ClampedPercent => Math.Min(100.0, Math.Max(0.0, PercentUsed));
    public bool IsWarning => PercentUsed >= 80.0 && PercentUsed < 100.0;
    public bool IsExceeded => PercentUsed >= 100.0;
}

public sealed class GoalAlertEventArgs : EventArgs
{
    public required ScreenTimeGoal Goal { get; init; }
    public required TimeSpan UsedToday { get; init; }
    public required bool IsExceeded { get; init; }
    public required string Title { get; init; }
    public required string Message { get; init; }
}

public sealed class BreakReminderEventArgs : EventArgs
{
    public required TimeSpan ContinuousActiveDuration { get; init; }
    public required int IntervalMinutes { get; init; }
    public required string Title { get; init; }
    public required string Message { get; init; }
}

public sealed class TrackingStatusSnapshot
{
    public TrackingState State { get; init; }
    public string? CurrentApplicationName { get; init; }
    public string? CurrentExecutableName { get; init; }
    public TimeSpan CurrentSessionElapsed { get; init; }
    public TimeSpan CurrentIdleElapsed { get; init; }
    public TimeSpan ContinuousActiveStreak { get; init; }
    public DateTime UpdatedUtc { get; init; }
}
