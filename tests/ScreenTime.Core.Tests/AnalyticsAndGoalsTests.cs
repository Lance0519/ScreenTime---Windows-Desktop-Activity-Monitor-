using Microsoft.Data.Sqlite;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;

namespace ScreenTime.Core.Tests;

public sealed class AnalyticsAndGoalsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ScreenTimeRepository _repo;
    private readonly AnalyticsService _analytics;
    private readonly GoalService _goals;

    public AnalyticsAndGoalsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"screentime_analytics_{Guid.NewGuid():N}.db");
        var db = new ScreenTimeDatabase(_dbPath);
        db.Initialize();
        _repo = new ScreenTimeRepository(db, TimeZoneInfo.Utc);
        _analytics = new AnalyticsService(_repo, TimeZoneInfo.Utc);
        _goals = new GoalService(_repo, _analytics);
    }

    [Fact]
    public void DailyOverview_ComputesHourlyProrationActiveIdleAndSessions()
    {
        var day = new DateOnly(2026, 6, 10);
        var chrome = _repo.UpsertApplication("chrome.exe", "Google Chrome", null, new DateTime(2026, 6, 10, 9, 45, 0, DateTimeKind.Utc));
        var code = _repo.UpsertApplication("code.exe", "Visual Studio Code", null, new DateTime(2026, 6, 10, 10, 30, 0, DateTimeKind.Utc));

        // 09:45 -> 10:15 (30m Chrome spanning hour 9 and hour 10)
        _repo.RecordActivityInterval(ActivityKind.Active, chrome.Id,
            new DateTime(2026, 6, 10, 9, 45, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 10, 10, 15, 0, DateTimeKind.Utc), "s1");

        // 10:15 -> 10:30 (15m Idle — splits into 2 active sessions!)
        _repo.RecordActivityInterval(ActivityKind.Idle, null,
            new DateTime(2026, 6, 10, 10, 15, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 10, 10, 30, 0, DateTimeKind.Utc), "i1");

        // 10:30 -> 11:30 (60m VS Code)
        _repo.RecordActivityInterval(ActivityKind.Active, code.Id,
            new DateTime(2026, 6, 10, 10, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 10, 11, 30, 0, DateTimeKind.Utc), "s2");

        var overview = _analytics.GetDailyOverview(day);

        Assert.Equal(TimeSpan.FromMinutes(90), overview.ActiveTime);
        Assert.Equal(TimeSpan.FromMinutes(15), overview.IdleTime);
        Assert.Equal(TimeSpan.FromMinutes(105), overview.TotalScreenTime);
        Assert.Equal(2, overview.ActiveSessionCount);
        Assert.Equal(2, overview.ApplicationsUsedCount);
        Assert.Equal("Visual Studio Code", overview.MostUsedApplication?.DisplayName);
        Assert.Equal(15, overview.HourlyDistribution[9].ActiveMinutes, precision: 1);
        Assert.Equal(45, overview.HourlyDistribution[10].ActiveMinutes, precision: 1);
        Assert.Equal(15, overview.HourlyDistribution[10].IdleMinutes, precision: 1);
        Assert.Equal(30, overview.HourlyDistribution[11].ActiveMinutes, precision: 1);
    }

    [Fact]
    public void AppHistory_SearchesSortsAndComparesDays()
    {
        var d1 = new DateTime(2026, 6, 9, 10, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2026, 6, 10, 10, 0, 0, DateTimeKind.Utc);

        var chrome = _repo.UpsertApplication("chrome.exe", "Google Chrome", null, d1);
        var spotify = _repo.UpsertApplication("spotify.exe", "Spotify", null, d1);

        _repo.RecordActivityInterval(ActivityKind.Active, chrome.Id, d1, d1.AddMinutes(40), "a1");
        _repo.RecordActivityInterval(ActivityKind.Active, spotify.Id, d1.AddHours(1), d1.AddHours(1).AddMinutes(20), "a2");
        _repo.RecordActivityInterval(ActivityKind.Active, chrome.Id, d2, d2.AddMinutes(70), "b1");

        var sortedByName = _analytics.GetApplicationUsageRange(new DateOnly(2026, 6, 9), new DateOnly(2026, 6, 10), null, AppSortBy.NameAscending);
        Assert.Equal("Google Chrome", sortedByName[0].DisplayName);
        Assert.Equal("Spotify", sortedByName[1].DisplayName);

        var searched = _analytics.GetApplicationUsageRange(new DateOnly(2026, 6, 9), new DateOnly(2026, 6, 10), "spot");
        Assert.Single(searched);
        Assert.Equal("Spotify", searched[0].DisplayName);

        var comparison = _analytics.CompareDays(new DateOnly(2026, 6, 9), new DateOnly(2026, 6, 10));
        var chromeDiff = comparison.Single(c => c.ExecutableName == "chrome.exe");
        Assert.Equal(TimeSpan.FromMinutes(30), chromeDiff.Delta);
    }

    [Fact]
    public void WeeklyComparison_ComputesCurrentVsPreviousWeek()
    {
        // Wednesday 2026-06-10 (Mon is June 8) vs Previous week Mon June 1
        var prevMon = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var currMon = new DateTime(2026, 6, 8, 10, 0, 0, DateTimeKind.Utc);
        var code = _repo.UpsertApplication("code.exe", "Visual Studio Code", null, prevMon);

        _repo.RecordActivityInterval(ActivityKind.Active, code.Id, prevMon, prevMon.AddHours(2), "w1");
        _repo.RecordActivityInterval(ActivityKind.Active, code.Id, currMon, currMon.AddHours(3), "w2");

        var weekly = _analytics.GetWeeklyComparison(new DateOnly(2026, 6, 10));
        Assert.Equal(TimeSpan.FromHours(3), weekly.CurrentWeekTotal);
        Assert.Equal(TimeSpan.FromHours(2), weekly.PreviousWeekTotal);
        Assert.Equal(50.0, weekly.PercentChange, precision: 1);
    }

    [Fact]
    public void GoalService_EvaluatesProgressAndFiresAlertsOncePerDay()
    {
        var day = new DateOnly(2026, 6, 10);
        var t0 = new DateTime(2026, 6, 10, 10, 0, 0, DateTimeKind.Utc);
        var discord = _repo.UpsertApplication("discord.exe", "Discord", null, t0);

        _repo.UpsertGoal(new ScreenTimeGoal { GoalType = GoalType.DailyTotal, DailyLimitMinutes = 60, IsEnabled = true });
        _repo.UpsertGoal(new ScreenTimeGoal { GoalType = GoalType.ApplicationLimit, ApplicationId = discord.Id, DailyLimitMinutes = 30, IsEnabled = true });

        // Record 50 minutes of Discord -> 83% of DailyTotal (warning) and 166% of Discord limit (exceeded!)
        _repo.RecordActivityInterval(ActivityKind.Active, discord.Id, t0, t0.AddMinutes(50), "g1");

        var alerts = new List<GoalAlertEventArgs>();
        _goals.GoalAlertTriggered += (_, e) => alerts.Add(e);

        _goals.EvaluateAlerts(day, notificationsEnabled: true);
        _goals.EvaluateAlerts(day, notificationsEnabled: true); // Second call must NOT duplicate alerts!

        Assert.Equal(2, alerts.Count);
        Assert.Contains(alerts, a => a.Goal.GoalType == GoalType.DailyTotal && !a.IsExceeded);
        Assert.Contains(alerts, a => a.Goal.GoalType == GoalType.ApplicationLimit && a.IsExceeded);
    }

    [Fact]
    public void ExportService_GeneratesValidCsvFiles()
    {
        var t0 = new DateTime(2026, 6, 10, 10, 0, 0, DateTimeKind.Utc);
        var chrome = _repo.UpsertApplication("chrome.exe", "Google Chrome", null, t0);
        _repo.RecordActivityInterval(ActivityKind.Active, chrome.Id, t0, t0.AddMinutes(25), "e1");

        var exporter = new ExportService(_repo, _analytics);
        var csvPath = Path.Combine(Path.GetTempPath(), $"screentime_export_{Guid.NewGuid():N}.csv");
        try
        {
            exporter.ExportApplicationSummaryCsv(csvPath, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 10));
            var content = File.ReadAllText(csvPath);
            Assert.Contains("Google Chrome", content);
            Assert.Contains("chrome.exe", content);
            Assert.Contains("25m", content);
        }
        finally
        {
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }
}
