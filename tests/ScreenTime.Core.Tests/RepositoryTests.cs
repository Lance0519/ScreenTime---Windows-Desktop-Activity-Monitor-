using Microsoft.Data.Sqlite;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;

namespace ScreenTime.Core.Tests;

public sealed class RepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ScreenTimeDatabase _db;
    private readonly ScreenTimeRepository _repo;

    public RepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"screentime_test_{Guid.NewGuid():N}.db");
        _db = new ScreenTimeDatabase(_dbPath);
        _db.Initialize();
        _repo = new ScreenTimeRepository(_db, TimeZoneInfo.Utc);
    }

    [Fact]
    public void SplitByLocalMidnight_SplitsMultiDayIntervalCleanly()
    {
        var start = new DateTime(2026, 5, 10, 23, 30, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 5, 11, 0, 45, 0, DateTimeKind.Utc);

        var slices = ScreenTimeRepository.SplitByLocalMidnight(start, end, TimeZoneInfo.Utc);

        Assert.Equal(2, slices.Count);
        Assert.Equal("2026-05-10", slices[0].LocalDate);
        Assert.Equal(TimeSpan.FromMinutes(30), slices[0].EndUtc - slices[0].StartUtc);
        Assert.Equal("2026-05-11", slices[1].LocalDate);
        Assert.Equal(TimeSpan.FromMinutes(45), slices[1].EndUtc - slices[1].StartUtc);
    }

    [Fact]
    public void RecordActivityInterval_PreventsOverlappingAndDuplicateRecords()
    {
        var t0 = new DateTime(2026, 5, 10, 10, 0, 0, DateTimeKind.Utc);
        var app = _repo.UpsertApplication("chrome.exe", "Google Chrome", null, t0);

        // First interval: 10:00 -> 10:10
        _repo.RecordActivityInterval(ActivityKind.Active, app.Id, t0, t0.AddMinutes(10), "g1");
        // Duplicate exact interval -> should be ignored
        var dupId = _repo.RecordActivityInterval(ActivityKind.Active, app.Id, t0, t0.AddMinutes(10), "g2");
        // Overlapping interval: 10:05 -> 10:15 -> should be clamped to 10:10 -> 10:15 (5 min)
        _repo.RecordActivityInterval(ActivityKind.Active, app.Id, t0.AddMinutes(5), t0.AddMinutes(15), "g3");

        Assert.Equal(0, dupId);
        var records = _repo.GetActivityRecords(new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10));
        Assert.Equal(2, records.Count);
        Assert.Equal(600, records[0].DurationSeconds, precision: 1);
        Assert.Equal(300, records[1].DurationSeconds, precision: 1);
        Assert.True(records[1].StartUtc >= records[0].EndUtc);
    }

    [Fact]
    public void ExtendActivityRecord_CrossesMidnightAndCreatesContinuation()
    {
        var t0 = new DateTime(2026, 5, 10, 23, 50, 0, DateTimeKind.Utc);
        var app = _repo.UpsertApplication("Code.exe", "Visual Studio Code", null, t0);

        var id = _repo.RecordActivityInterval(ActivityKind.Active, app.Id, t0, t0.AddMinutes(5), "sess-mid");
        var tailId = _repo.ExtendActivityRecord(id, t0.AddMinutes(25)); // 00:15 next day

        Assert.NotEqual(id, tailId);
        var day1 = _repo.GetActivityRecords(new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10));
        var day2 = _repo.GetActivityRecords(new DateOnly(2026, 5, 11), new DateOnly(2026, 5, 11));

        Assert.Single(day1);
        Assert.Single(day2);
        Assert.Equal(600, day1[0].DurationSeconds, precision: 1);
        Assert.Equal(900, day2[0].DurationSeconds, precision: 1);
        Assert.False(day1[0].IsContinuation);
        Assert.True(day2[0].IsContinuation);
    }

    [Fact]
    public void UpsertApplication_GroupsSameExecutableCaseInsensitively()
    {
        var t0 = new DateTime(2026, 5, 10, 9, 0, 0, DateTimeKind.Utc);
        var a1 = _repo.UpsertApplication("CHROME.EXE", "Google Chrome", @"C:\Chrome\chrome.exe", t0);
        var a2 = _repo.UpsertApplication("chrome.exe", "Google Chrome", @"C:\Chrome\chrome.exe", t0.AddHours(1));

        Assert.Equal(a1.Id, a2.Id);
        Assert.Single(_repo.GetAllApplications());
    }

    [Fact]
    public void CloseOrphanedSystemSessions_RecoversFromUnexpectedShutdown()
    {
        var t0 = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var app = _repo.UpsertApplication("code.exe", "Visual Studio Code", null, t0);
        _repo.StartSystemSession(SystemSessionKind.Awake, "Startup", t0);
        _repo.RecordActivityInterval(ActivityKind.Active, app.Id, t0, t0.AddMinutes(30), "g1");

        // Simulate restart after power cut 2 hours later
        _repo.CloseOrphanedSystemSessions(t0.AddHours(2));

        var sessions = _repo.GetSystemSessions(new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10));
        Assert.Single(sessions);
        Assert.Equal("UnexpectedShutdown", sessions[0].EndReason);
        Assert.Equal(t0.AddMinutes(30), sessions[0].EndUtc);
    }

    [Fact]
    public void Settings_RoundTripsAllFieldsAndCustomExclusions()
    {
        var s = new AppSettings
        {
            IdleThresholdSeconds = 420,
            PollingIntervalMs = 2000,
            StartWithWindows = true,
            MinimizeToTray = false,
            EnableNotifications = false,
            Theme = "Light",
            CustomExcludedExecutables = ["gamebar.exe", "OBS64"]
        };

        _repo.SaveSettings(s);
        var loaded = _repo.LoadSettings();

        Assert.Equal(420, loaded.IdleThresholdSeconds);
        Assert.Equal(2000, loaded.PollingIntervalMs);
        Assert.True(loaded.StartWithWindows);
        Assert.False(loaded.MinimizeToTray);
        Assert.False(loaded.EnableNotifications);
        Assert.Equal("Light", loaded.Theme);
        Assert.Contains("gamebar.exe", loaded.CustomExcludedExecutables);
        Assert.Contains("obs64.exe", loaded.CustomExcludedExecutables);
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("Nord")]
    [InlineData("Forest")]
    [InlineData("Espresso")]
    [InlineData("Paper")]
    public void Settings_PersistsAllSixThemes(string themeKey)
    {
        var s = new AppSettings { Theme = themeKey };
        _repo.SaveSettings(s);
        var loaded = _repo.LoadSettings();
        Assert.Equal(themeKey, loaded.Theme);
    }

    [Fact]
    public void Database_CreatesPerformanceIndexesAndUserVersion()
    {
        using var conn = _db.CreateConnection();
        using var versionCmd = conn.CreateCommand();
        versionCmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(versionCmd.ExecuteScalar());
        Assert.True(version >= 1);

        using var idxCmd = conn.CreateCommand();
        idxCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'ActivityRecords';";
        var indexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var r = idxCmd.ExecuteReader();
        while (r.Read())
        {
            indexes.Add(r.GetString(0));
        }

        Assert.Contains("IX_ActivityRecords_EndUtc", indexes);
        Assert.Contains("IX_ActivityRecords_SessionGroup", indexes);
    }

    [Fact]
    public void GetDailyDurationTotals_AggregatesActiveAndIdleAndExcludesExcludedApps()
    {
        var t0 = new DateTime(2026, 5, 10, 9, 0, 0, DateTimeKind.Utc);
        var code = _repo.UpsertApplication("code.exe", "VS Code", null, t0);
        var hidden = _repo.UpsertApplication("hidden.exe", "Hidden", null, t0);
        _repo.SetApplicationExcluded(hidden.Id, true);

        _repo.RecordActivityInterval(ActivityKind.Active, code.Id, t0, t0.AddMinutes(30), "g1");
        _repo.RecordActivityInterval(ActivityKind.Active, hidden.Id, t0.AddMinutes(30), t0.AddMinutes(50), "g2");
        _repo.RecordActivityInterval(ActivityKind.Idle, null, t0.AddMinutes(50), t0.AddMinutes(60), "g3");

        var totals = _repo.GetDailyDurationTotals(new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10));
        Assert.True(totals.TryGetValue("2026-05-10", out var dayTotals));
        Assert.Equal(1800, dayTotals.ActiveSeconds, precision: 1);
        Assert.Equal(600, dayTotals.IdleSeconds, precision: 1);
    }

    [Fact]
    public void Settings_RoundTripsBreakReminderOptions_AndApplicationCategoriesUpdate()
    {
        var s = new AppSettings
        {
            BreakReminderEnabled = true,
            BreakReminderIntervalMinutes = 30,
            BreakResetIdleMinutes = 5,
            BreakReminderMessage = "Stand up and stretch!"
        };
        _repo.SaveSettings(s);
        var loaded = _repo.LoadSettings();

        Assert.True(loaded.BreakReminderEnabled);
        Assert.Equal(30, loaded.BreakReminderIntervalMinutes);
        Assert.Equal(5, loaded.BreakResetIdleMinutes);
        Assert.Equal("Stand up and stretch!", loaded.BreakReminderMessage);

        var t0 = new DateTime(2026, 5, 10, 9, 0, 0, DateTimeKind.Utc);
        var code = _repo.UpsertApplication("code.exe", "Visual Studio Code", null, t0);
        Assert.Equal("Development", code.Category);

        _repo.SetApplicationCategory(code.Id, "Productivity");
        var updated = _repo.GetAllApplications().Single(a => a.Id == code.Id);
        Assert.Equal("Productivity", updated.Category);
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
