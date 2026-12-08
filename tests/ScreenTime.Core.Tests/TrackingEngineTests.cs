using Microsoft.Data.Sqlite;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Tests;

public sealed class TrackingEngineTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ScreenTimeRepository _repo;
    private readonly FakeClock _clock;
    private readonly FakeForegroundProvider _fg;
    private readonly FakeIdleProvider _idle;

    public TrackingEngineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"screentime_engine_{Guid.NewGuid():N}.db");
        var db = new ScreenTimeDatabase(_dbPath);
        db.Initialize();
        _repo = new ScreenTimeRepository(db, TimeZoneInfo.Utc);
        _clock = new FakeClock(new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc));
        _fg = new FakeForegroundProvider();
        _idle = new FakeIdleProvider();
    }

    [Fact]
    public void Engine_TracksAppSwitchesWithoutOverlaps()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Test");

        _fg.Current = new ForegroundAppSnapshot("chrome.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();

        _clock.Advance(TimeSpan.FromSeconds(40));
        engine.PollOnce();

        // Switch to VS Code
        _fg.Current = new ForegroundAppSnapshot("code.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();

        _clock.Advance(TimeSpan.FromSeconds(50));
        engine.Stop("TestEnd");

        var records = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Equal(2, records.Count);
        Assert.Equal("Google Chrome", records[0].DisplayName);
        Assert.Equal(40, records[0].DurationSeconds, precision: 1);
        Assert.Equal("Visual Studio Code", records[1].DisplayName);
        Assert.Equal(50, records[1].DurationSeconds, precision: 1);
        Assert.True(records[1].StartUtc >= records[0].EndUtc);
    }

    [Fact]
    public void Engine_BackDatesIdleTransitionAndResumesCleanly()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Test");

        // Active in Chrome for 2 minutes
        _fg.Current = new ForegroundAppSnapshot("chrome.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(30));
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(30));
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(60));
        engine.PollOnce();

        // User stops interacting at T+120s. Simulate 5 minutes passing with idle growing up to 300s (default threshold).
        for (int s = 30; s <= 300; s += 30)
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            _idle.IdleTime = TimeSpan.FromSeconds(s);
            engine.PollOnce();
        }

        Assert.Equal(TrackingState.Idle, engine.CurrentState);

        // Stay idle 2 more minutes
        _clock.Advance(TimeSpan.FromSeconds(120));
        _idle.IdleTime = TimeSpan.FromSeconds(420);
        engine.PollOnce();

        // User moves mouse -> resumes active in Discord!
        _clock.Advance(TimeSpan.FromSeconds(10));
        _idle.IdleTime = TimeSpan.Zero;
        _fg.Current = new ForegroundAppSnapshot("discord.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();

        Assert.Equal(TrackingState.Active, engine.CurrentState);
        _clock.Advance(TimeSpan.FromSeconds(60));
        engine.Stop("TestEnd");

        var records = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        var activeChrome = records.Where(r => r.Kind == ActivityKind.Active && r.ExecutableName == "chrome.exe").Sum(r => r.DurationSeconds);
        var idleTotal = records.Where(r => r.Kind == ActivityKind.Idle).Sum(r => r.DurationSeconds);
        var activeDiscord = records.Where(r => r.Kind == ActivityKind.Active && r.ExecutableName == "discord.exe").Sum(r => r.DurationSeconds);

        // Chrome should be ~120s (idle 300s trimmed back!), Idle ~430s, Discord ~60s
        Assert.InRange(activeChrome, 118, 122);
        Assert.InRange(idleTotal, 425, 435);
        Assert.InRange(activeDiscord, 58, 62);
    }

    [Fact]
    public void Engine_IgnoresDesktopShell_WhileTrackingRealFileExplorer()
    {
        var resolver = new ApplicationNameResolver();

        Assert.True(resolver.IsIgnoredWindow("LockApp.exe", "Windows.UI.Core.CoreWindow"));
        Assert.True(resolver.IsIgnoredWindow("StartMenuExperienceHost.exe", "Windows.UI.Core.CoreWindow"));
        Assert.True(resolver.IsIgnoredWindow("explorer.exe", "Progman"));
        Assert.True(resolver.IsIgnoredWindow("explorer.exe", "Shell_TrayWnd"));
        Assert.False(resolver.IsIgnoredWindow("explorer.exe", "CabinetWClass"));
    }

    [Fact]
    public void Engine_HandlesLockUnlockAndSleepResumeSessions()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        _fg.Current = new ForegroundAppSnapshot("spotify.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(30));

        engine.HandleSessionLocked();
        Assert.Equal(TrackingState.Locked, engine.CurrentState);

        // 10 minutes pass while locked — polling must NOT record active time!
        _clock.Advance(TimeSpan.FromMinutes(10));
        engine.PollOnce();

        engine.HandleSessionUnlocked();
        Assert.Equal(TrackingState.Active, engine.CurrentState);

        engine.HandleSystemSuspend();
        Assert.Equal(TrackingState.Sleeping, engine.CurrentState);

        _clock.Advance(TimeSpan.FromHours(1));
        engine.HandleSystemResume();
        engine.Stop("Shutdown");

        var records = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Single(records);
        Assert.Equal(30, records[0].DurationSeconds, precision: 1);

        var sysSessions = _repo.GetSystemSessions(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Contains(sysSessions, s => s.Kind == SystemSessionKind.Locked);
        Assert.Contains(sysSessions, s => s.Kind == SystemSessionKind.Sleeping);
        Assert.Contains(sysSessions, s => s.Kind == SystemSessionKind.Awake && s.EndReason == "Shutdown");
    }

    [Fact]
    public void Engine_DetectsUnannouncedSleepGap_DoesNotCountSleepAsScreenTime()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        _fg.Current = new ForegroundAppSnapshot("code.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(20));
        engine.PollOnce();

        // Sudden 5-hour clock jump without a Suspend event (e.g. lid close / instant hibernation)
        _clock.Advance(TimeSpan.FromHours(5));
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(30));
        engine.Stop("AppExit");

        var totalActive = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1))
            .Sum(r => r.DurationSeconds);

        // Must be ~50 seconds, NOT 5 hours!
        Assert.InRange(totalActive, 48, 52);
    }

    [Fact]
    public void Engine_RecordsUwpApplicationFrameHostFallback_ByWindowTitle()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        // UWP app whose child PID could not be resolved, but has a window title ("Calculator")
        _fg.Current = new ForegroundAppSnapshot("ApplicationFrameHost.exe", @"C:\Windows\System32\ApplicationFrameHost.exe", "ApplicationFrameWindow", "Calculator");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(25));

        // Another UWP app ("Settings")
        _fg.Current = new ForegroundAppSnapshot("ApplicationFrameHost.exe", @"C:\Windows\System32\ApplicationFrameHost.exe", "ApplicationFrameWindow", "Settings");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(35));

        // Empty-title ApplicationFrameHost shell host should be ignored
        _fg.Current = new ForegroundAppSnapshot("ApplicationFrameHost.exe", null, "ApplicationFrameWindow", "");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(10));
        engine.Stop("AppExit");

        var records = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Equal(2, records.Count);
        Assert.Equal("Calculator", records[0].DisplayName);
        Assert.Equal("uwp-calculator.app", records[0].ExecutableName);
        Assert.Equal(25, records[0].DurationSeconds, precision: 1);
        Assert.Equal("Settings", records[1].DisplayName);
        Assert.Equal("uwp-settings.app", records[1].ExecutableName);
        Assert.Equal(35, records[1].DurationSeconds, precision: 1);
    }

    [Fact]
    public void Engine_RecordsRapidAppSwitches_AndFlushesLiveDuration()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        string[] apps = ["chrome.exe", "code.exe", "discord.exe", "notepad.exe"];
        foreach (var exe in apps)
        {
            _fg.Current = new ForegroundAppSnapshot(exe, null, "TestWindow", exe);
            engine.PollOnce();
            _clock.Advance(TimeSpan.FromSeconds(3));
        }

        // Flush live open record BEFORE stopping — verify Notepad already has its full 3s committed!
        engine.FlushCurrentRecord();
        var liveRecords = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Equal(4, liveRecords.Count);
        Assert.All(liveRecords, r => Assert.InRange(r.DurationSeconds, 2.5, 3.5));

        engine.Stop("AppExit");
    }

    [Fact]
    public void Engine_RecordsProtectedAppWithoutPath_UsingTitleFallback()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        // Simulates an elevated/protected process whose image path could not be read
        _fg.Current = new ForegroundAppSnapshot("pid-4812.exe", null, "UnrealWindow", "Valorant");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(45));
        engine.Stop("AppExit");

        var records = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1));
        Assert.Single(records);
        Assert.Equal("Valorant", records[0].DisplayName);
        Assert.Equal("protected-valorant.app", records[0].ExecutableName);
        Assert.Equal(45, records[0].DurationSeconds, precision: 1);
    }

    [Fact]
    public void Engine_ProtectedAppWithDifferentPids_GroupsUnderStableIdentity()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        _fg.Current = new ForegroundAppSnapshot("pid-4812.exe", null, "UnrealWindow", "Valorant");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(20));

        _fg.Current = new ForegroundAppSnapshot("chrome.exe", null, "Chrome_WidgetWin_1", "Browser");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(10));

        // Same protected app relaunched with a different PID
        _fg.Current = new ForegroundAppSnapshot("pid-9920.exe", null, "UnrealWindow", "Valorant");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(25));
        engine.Stop("AppExit");

        var apps = _repo.GetAllApplications();
        Assert.Single(apps, a => a.ExecutableName == "protected-valorant.app");
        var valorantTotal = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1))
            .Where(r => r.ExecutableName == "protected-valorant.app")
            .Sum(r => r.DurationSeconds);
        Assert.Equal(45, valorantTotal, precision: 1);
    }

    [Fact]
    public void Engine_ResumeWhileLocked_StaysLockedUntilUnlocked()
    {
        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        engine.Start("Startup");

        _fg.Current = new ForegroundAppSnapshot("code.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(30));

        engine.HandleSessionLocked();
        Assert.Equal(TrackingState.Locked, engine.CurrentState);

        engine.HandleSystemSuspend();
        Assert.Equal(TrackingState.Sleeping, engine.CurrentState);

        // System wakes up while still on the Lock Screen — must NOT resume Active tracking!
        _clock.Advance(TimeSpan.FromHours(1));
        engine.HandleSystemResume();
        Assert.Equal(TrackingState.Locked, engine.CurrentState);

        _clock.Advance(TimeSpan.FromMinutes(5));
        engine.PollOnce();

        // User unlocks the Lock Screen -> tracking resumes cleanly
        engine.HandleSessionUnlocked();
        Assert.Equal(TrackingState.Active, engine.CurrentState);

        engine.PollOnce();
        _clock.Advance(TimeSpan.FromSeconds(20));
        engine.Stop("AppExit");

        var totalActive = _repo.GetActivityRecords(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1))
            .Sum(r => r.DurationSeconds);
        Assert.InRange(totalActive, 48, 52);
    }

    [Fact]
    public void Engine_BreakReminder_FiresAfterContinuousStreak_AndResetsAfterLockBreak()
    {
        var settings = _repo.LoadSettings();
        settings.BreakReminderEnabled = true;
        settings.BreakReminderIntervalMinutes = 20;
        settings.BreakResetIdleMinutes = 2;
        settings.EnableNotifications = true;
        _repo.SaveSettings(settings);

        using var engine = new ActivityTrackingEngine(_repo, _fg, _idle, new ApplicationNameResolver(), _clock, hookSystemEvents: false);
        var reminders = new List<BreakReminderEventArgs>();
        engine.BreakReminderTriggered += (_, e) => reminders.Add(e);

        engine.Start("Startup");

        // Advance in 30-second ticks (under the 60s unannounced-sleep threshold) across an app switch
        _fg.Current = new ForegroundAppSnapshot("code.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        for (int i = 0; i < 20; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            engine.PollOnce();
        }
        _fg.Current = new ForegroundAppSnapshot("chrome.exe", null, "Chrome_WidgetWin_1");
        engine.PollOnce();
        Assert.Empty(reminders);

        for (int i = 0; i < 20; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            engine.PollOnce();
        }
        Assert.Single(reminders);

        // Next poll 30 seconds later must not spam another reminder
        _clock.Advance(TimeSpan.FromSeconds(30));
        engine.PollOnce();
        Assert.Single(reminders);

        // Take a 3-minute lock break -> resets continuous stretch timer
        engine.HandleSessionLocked();
        _clock.Advance(TimeSpan.FromMinutes(3));
        engine.HandleSessionUnlocked();
        engine.PollOnce();
        Assert.True(engine.GetStatusSnapshot().ContinuousActiveStreak < TimeSpan.FromMinutes(1));

        // Another 20 minutes active -> fires second reminder
        for (int i = 0; i < 40; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            engine.PollOnce();
        }
        Assert.Equal(2, reminders.Count);

        engine.Stop("AppExit");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    private sealed class FakeClock(DateTime startUtc) : IClock
    {
        public DateTime UtcNow { get; private set; } = startUtc;
        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }

    private sealed class FakeForegroundProvider : IForegroundWindowProvider
    {
        public ForegroundAppSnapshot? Current { get; set; }
        public ForegroundAppSnapshot? GetForegroundApp() => Current;
    }

    private sealed class FakeIdleProvider : IIdleTimeProvider
    {
        public TimeSpan IdleTime { get; set; } = TimeSpan.Zero;
        public TimeSpan GetIdleTime() => IdleTime;
    }
}
