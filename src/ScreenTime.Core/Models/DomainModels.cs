namespace ScreenTime.Core.Models;

public enum ActivityKind
{
    Active = 0,
    Idle = 1
}

public enum SystemSessionKind
{
    Awake = 0,
    Locked = 1,
    Sleeping = 2
}

public enum GoalType
{
    DailyTotal = 0,
    ApplicationLimit = 1
}

public enum TrackingState
{
    Stopped = 0,
    Active = 1,
    Idle = 2,
    Locked = 3,
    Sleeping = 4,
    Paused = 5
}

public sealed class ApplicationInfo
{
    public long Id { get; set; }
    public string ExecutableName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public bool IsExcluded { get; set; }
    public string Category { get; set; } = "Other";
    public string CategorySource { get; set; } = "Auto";
}

public sealed class ActivityRecord
{
    public long Id { get; set; }
    public ActivityKind Kind { get; set; }
    public long? ApplicationId { get; set; }
    public string? ExecutableName { get; set; }
    public string? DisplayName { get; set; }
    public string? ExecutablePath { get; set; }
    public string? Category { get; set; }
    public string? CategorySource { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public double DurationSeconds { get; set; }
    public string LocalDate { get; set; } = string.Empty;
    public string SessionGroupId { get; set; } = string.Empty;
    public bool IsContinuation { get; set; }
}

public sealed class SystemSessionRecord
{
    public long Id { get; set; }
    public SystemSessionKind Kind { get; set; }
    public string StartReason { get; set; } = string.Empty;
    public string? EndReason { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public string LocalDate { get; set; } = string.Empty;

    public TimeSpan Duration => ((EndUtc ?? DateTime.UtcNow) - StartUtc) > TimeSpan.Zero
        ? (EndUtc ?? DateTime.UtcNow) - StartUtc
        : TimeSpan.Zero;
}

public sealed class ScreenTimeGoal
{
    public long Id { get; set; }
    public GoalType GoalType { get; set; }
    public long? ApplicationId { get; set; }
    public string? ExecutableName { get; set; }
    public string? ApplicationDisplayName { get; set; }
    public int DailyLimitMinutes { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool NotifyOnWarning { get; set; } = true;
    public bool NotifyOnExceeded { get; set; } = true;
    public DateTime UpdatedUtc { get; set; }
}

public sealed class AppSettings
{
    public int IdleThresholdSeconds { get; set; } = 300;
    public int PollingIntervalMs { get; set; } = 1000;
    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public string Theme { get; set; } = "Light";
    public List<string> CustomExcludedExecutables { get; set; } = new();
    public int MergeShortGapSeconds { get; set; } = 3;
    public bool BreakReminderEnabled { get; set; } = false;
    public int BreakReminderIntervalMinutes { get; set; } = 45;
    public int BreakResetIdleMinutes { get; set; } = 2;
    public string BreakReminderMessage { get; set; } = "Time to rest your eyes, stretch, and hydrate.";
    public bool EnableOnlineCategoryLookup { get; set; } = true;
}

public sealed class CategoryLookupCacheEntry
{
    public string ExecutableName { get; set; } = string.Empty;
    public string QueryTerm { get; set; } = string.Empty;
    public string? ResolvedCategory { get; set; }
    public string? Provider { get; set; }
    public string? Description { get; set; }
    public DateTime CheckedUtc { get; set; }
}
