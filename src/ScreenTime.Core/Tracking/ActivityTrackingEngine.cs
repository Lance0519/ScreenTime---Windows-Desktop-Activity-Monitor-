using Microsoft.Win32;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;

namespace ScreenTime.Core.Tracking;

public sealed class ActivityTrackingEngine : IDisposable
{
    private readonly ScreenTimeRepository _repository;
    private readonly IForegroundWindowProvider _foregroundProvider;
    private readonly IIdleTimeProvider _idleProvider;
    private readonly ApplicationNameResolver _nameResolver;
    private readonly IClock _clock;
    private readonly bool _hookSystemEvents;

    private readonly object _sync = new();
    private readonly Dictionary<string, (ApplicationInfo App, DateTime LastDbSyncUtc)> _appCache = new(StringComparer.OrdinalIgnoreCase);

    private Timer? _timer;
    private bool _disposed;
    private bool _isRunning;
    private int _foregroundPollQueued;

    private AppSettings _settings;
    private TrackingState _state = TrackingState.Stopped;

    // Open activity tracking cursor
    private long _currentRecordId;
    private ActivityKind? _currentRecordKind;
    private long? _currentAppId;
    private string? _currentExeName;
    private string? _currentDisplayName;
    private DateTime _currentIntervalStartUtc;
    private DateTime _currentCommittedEndUtc;
    private DateTime _lastCheckpointUtc;
    private DateTime _lastTickUtc;
    private string _currentSessionGroupId = string.Empty;

    // Brief ignored-window grace state (e.g. clicking taskbar or Start briefly)
    private DateTime? _ignoredSinceUtc;

    // Open system session cursor (Awake / Locked / Sleeping)
    private long _currentSystemSessionId;

    private const int CheckpointSeconds = 10;

    public event EventHandler<TrackingStatusSnapshot>? StatusChanged;
    public event EventHandler? DataUpdated;

    public ActivityTrackingEngine(
        ScreenTimeRepository repository,
        IForegroundWindowProvider? foregroundProvider = null,
        IIdleTimeProvider? idleProvider = null,
        ApplicationNameResolver? nameResolver = null,
        IClock? clock = null,
        bool hookSystemEvents = true)
    {
        _repository = repository;
        _foregroundProvider = foregroundProvider ?? new WindowsForegroundWindowProvider();
        _idleProvider = idleProvider ?? new WindowsIdleTimeProvider();
        _nameResolver = nameResolver ?? new ApplicationNameResolver();
        _clock = clock ?? new SystemClock();
        _hookSystemEvents = hookSystemEvents;
        _settings = _repository.LoadSettings();
    }

    public TrackingState CurrentState
    {
        get { lock (_sync) return _state; }
    }

    public TrackingStatusSnapshot GetStatusSnapshot()
    {
        lock (_sync)
        {
            var now = _clock.UtcNow;
            var elapsed = _currentRecordId > 0 && now > _currentIntervalStartUtc
                ? now - _currentIntervalStartUtc
                : TimeSpan.Zero;

            return new TrackingStatusSnapshot
            {
                State = _state,
                CurrentApplicationName = _state == TrackingState.Active ? _currentDisplayName : null,
                CurrentExecutableName = _state == TrackingState.Active ? _currentExeName : null,
                CurrentSessionElapsed = _state == TrackingState.Active ? elapsed : TimeSpan.Zero,
                CurrentIdleElapsed = _state == TrackingState.Idle ? elapsed : TimeSpan.Zero,
                UpdatedUtc = now
            };
        }
    }

    public void Start(string startReason = "Startup")
    {
        lock (_sync)
        {
            if (_isRunning)
            {
                return;
            }

            _settings = _repository.LoadSettings();
            var now = _clock.UtcNow;
            _repository.CloseOrphanedSystemSessions(now);
            _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Awake, startReason, now);

            _state = TrackingState.Active;
            _lastTickUtc = now;
            _lastCheckpointUtc = now;
            _isRunning = true;

            if (_hookSystemEvents)
            {
                SystemEvents.SessionSwitch += OnSystemSessionSwitch;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                SystemEvents.SessionEnding += OnSessionEnding;
            }

            _timer = new Timer(_ => SafePollTick(), null, 0, Math.Max(500, _settings.PollingIntervalMs));
        }

        RaiseStatusChanged();
    }

    public void Stop(string endReason = "AppExit")
    {
        lock (_sync)
        {
            if (!_isRunning)
            {
                return;
            }

            _isRunning = false;
            _timer?.Dispose();
            _timer = null;

            if (_hookSystemEvents)
            {
                SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionEnding -= OnSessionEnding;
            }

            var now = _clock.UtcNow;
            FinalizeOpenRecordInternal(now);
            EndCurrentSystemSessionInternal(endReason, now);
            _repository.OptimizeDatabase();
            _state = TrackingState.Stopped;
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        lock (_sync)
        {
            if (!_isRunning || _state == TrackingState.Paused)
            {
                return;
            }

            var now = _clock.UtcNow;
            FinalizeOpenRecordInternal(now);
            _state = TrackingState.Paused;
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (!_isRunning || _state != TrackingState.Paused)
            {
                return;
            }

            var now = _clock.UtcNow;
            _lastTickUtc = now;
            _state = TrackingState.Active;
        }

        SafePollTick();
        RaiseStatusChanged();
    }

    public void ApplySettings(AppSettings updated)
    {
        lock (_sync)
        {
            _settings = updated;
            _appCache.Clear();
            if (_isRunning && _timer is not null)
            {
                _timer.Change(0, Math.Max(500, _settings.PollingIntervalMs));
            }
        }
    }

    public void InvalidateApplicationCache()
    {
        lock (_sync)
        {
            _appCache.Clear();
        }
    }

    /// <summary>
    /// Called by WindowsForegroundEventHook on EVENT_SYSTEM_FOREGROUND for instant app switch tracking.
    /// Coalesced onto the thread pool so the Windows UI message pump is never blocked.
    /// </summary>
    public void NotifyForegroundWindowChanged()
    {
        if (!_isRunning || Interlocked.Exchange(ref _foregroundPollQueued, 1) == 1)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                SafePollTick();
            }
            finally
            {
                Interlocked.Exchange(ref _foregroundPollQueued, 0);
            }
        });
    }

    /// <summary>
    /// Flushes the currently open in-progress record to SQLite so live dashboards show up-to-the-second totals.
    /// </summary>
    public void FlushCurrentRecord()
    {
        lock (_sync)
        {
            if (!_isRunning || _currentRecordId <= 0 || _state is TrackingState.Paused or TrackingState.Locked or TrackingState.Sleeping)
            {
                return;
            }

            var now = _clock.UtcNow;
            if (now > _currentCommittedEndUtc && (now - _lastCheckpointUtc).TotalSeconds >= 1.5)
            {
                _currentRecordId = _repository.ExtendActivityRecord(_currentRecordId, now);
                _currentCommittedEndUtc = now;
                _lastCheckpointUtc = now;
            }
        }
    }

    /// <summary>
    /// Publicly callable single poll step (also used deterministically by unit tests).
    /// </summary>
    public void PollOnce()
    {
        bool dataChanged = false;
        bool stateOrAppChanged = false;

        lock (_sync)
        {
            if (!_isRunning || _state is TrackingState.Paused or TrackingState.Locked or TrackingState.Sleeping)
            {
                return;
            }

            var prevState = _state;
            var prevExe = _currentExeName;
            var now = _clock.UtcNow;

            // Detect unannounced sleep / hibernation via large wall-clock gap between ticks.
            var maxExpectedGap = TimeSpan.FromSeconds(Math.Max(60, (_settings.PollingIntervalMs / 1000.0) * 15));
            if (_lastTickUtc != default && (now - _lastTickUtc) > maxExpectedGap)
            {
                FinalizeOpenRecordInternal(_lastTickUtc);
                EndCurrentSystemSessionInternal("DetectedSleepGap", _lastTickUtc);
                _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Awake, "DetectedResume", now);
                _state = TrackingState.Active;
                dataChanged = true;
            }

            _lastTickUtc = now;

            var idleThreshold = TimeSpan.FromSeconds(Math.Clamp(_settings.IdleThresholdSeconds, 30, 3600));
            var idleDuration = _idleProvider.GetIdleTime();
            var isIdleNow = idleDuration >= idleThreshold;

            if (isIdleNow)
            {
                dataChanged |= HandleIdleTickInternal(now, idleDuration);
            }
            else
            {
                dataChanged |= HandleActiveTickInternal(now, idleDuration);
            }

            stateOrAppChanged = prevState != _state || !string.Equals(prevExe, _currentExeName, StringComparison.OrdinalIgnoreCase);
        }

        if (stateOrAppChanged)
        {
            RaiseStatusChanged();
        }
        if (dataChanged)
        {
            DataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    public void HandleSessionLocked()
    {
        lock (_sync)
        {
            if (!_isRunning || _state == TrackingState.Locked)
            {
                return;
            }

            var now = _clock.UtcNow;
            FinalizeOpenRecordInternal(now);
            EndCurrentSystemSessionInternal("Locked", now);
            _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Locked, "Locked", now);
            _state = TrackingState.Locked;
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void HandleSessionUnlocked()
    {
        lock (_sync)
        {
            if (!_isRunning)
            {
                return;
            }

            var now = _clock.UtcNow;
            EndCurrentSystemSessionInternal("Unlocked", now);
            _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Awake, "Unlocked", now);
            _lastTickUtc = now;
            if (_state != TrackingState.Paused)
            {
                _state = TrackingState.Active;
            }
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void HandleSystemSuspend()
    {
        lock (_sync)
        {
            if (!_isRunning || _state == TrackingState.Sleeping)
            {
                return;
            }

            var now = _clock.UtcNow;
            FinalizeOpenRecordInternal(now);
            EndCurrentSystemSessionInternal("Sleep", now);
            _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Sleeping, "Sleep", now);
            _state = TrackingState.Sleeping;
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void HandleSystemResume()
    {
        lock (_sync)
        {
            if (!_isRunning)
            {
                return;
            }

            var now = _clock.UtcNow;
            EndCurrentSystemSessionInternal("Resume", now);
            _currentSystemSessionId = _repository.StartSystemSession(SystemSessionKind.Awake, "Resume", now);
            _lastTickUtc = now;
            if (_state != TrackingState.Paused)
            {
                _state = TrackingState.Active;
            }
        }

        RaiseStatusChanged();
        DataUpdated?.Invoke(this, EventArgs.Empty);
    }

    private bool HandleIdleTickInternal(DateTime nowUtc, TimeSpan idleDuration)
    {
        if (_state == TrackingState.Idle)
        {
            if (_currentRecordId > 0 && (nowUtc - _lastCheckpointUtc).TotalSeconds >= CheckpointSeconds)
            {
                _currentRecordId = _repository.ExtendActivityRecord(_currentRecordId, nowUtc);
                _currentCommittedEndUtc = nowUtc;
                _lastCheckpointUtc = nowUtc;
                return true;
            }
            return false;
        }

        // Transitioning from Active -> Idle.
        // Back-date idle start so the inactivity period before threshold is not counted as active time.
        var idleStartUtc = nowUtc - idleDuration;
        if (_currentRecordId > 0 && _currentRecordKind == ActivityKind.Active)
        {
            if (idleStartUtc < _currentIntervalStartUtc)
            {
                idleStartUtc = _currentIntervalStartUtc;
            }

            _repository.TrimRecordsAfter(_currentSessionGroupId, idleStartUtc);
            ResetOpenRecordCursor();
        }
        else if (idleStartUtc > nowUtc)
        {
            idleStartUtc = nowUtc;
        }

        _state = TrackingState.Idle;
        _ignoredSinceUtc = null;
        _currentSessionGroupId = Guid.NewGuid().ToString("N");
        _currentRecordKind = ActivityKind.Idle;
        _currentAppId = null;
        _currentExeName = null;
        _currentDisplayName = null;
        _currentIntervalStartUtc = idleStartUtc;
        _currentRecordId = _repository.RecordActivityInterval(
            ActivityKind.Idle,
            applicationId: null,
            startUtc: idleStartUtc,
            endUtc: nowUtc,
            sessionGroupId: _currentSessionGroupId);
        _currentCommittedEndUtc = nowUtc;
        _lastCheckpointUtc = nowUtc;
        return true;
    }

    private bool HandleActiveTickInternal(DateTime nowUtc, TimeSpan idleDuration)
    {
        bool changed = false;

        // Resuming from Idle -> Active.
        if (_state == TrackingState.Idle)
        {
            var activityResumedUtc = nowUtc - idleDuration;
            if (activityResumedUtc < _currentIntervalStartUtc)
            {
                activityResumedUtc = nowUtc;
            }

            if (_currentRecordId > 0)
            {
                _currentRecordId = _repository.ExtendActivityRecord(_currentRecordId, activityResumedUtc);
            }

            ResetOpenRecordCursor();
            _state = TrackingState.Active;
            changed = true;
        }

        var fg = _foregroundProvider.GetForegroundApp();
        if (fg is null || _nameResolver.IsIgnoredWindow(fg.ExecutableName, fg.WindowClassName, _settings.CustomExcludedExecutables, fg.WindowTitle))
        {
            // Give a brief grace period (e.g. Start menu/taskbar click) before closing the active app session.
            _ignoredSinceUtc ??= nowUtc;
            if (_currentRecordId > 0 && (nowUtc - _ignoredSinceUtc.Value).TotalSeconds > Math.Max(3, _settings.MergeShortGapSeconds))
            {
                FinalizeOpenRecordInternal(_ignoredSinceUtc.Value);
                changed = true;
            }
            return changed;
        }

        _ignoredSinceUtc = null;
        var (canonicalExe, displayName) = _nameResolver.ResolveApplicationIdentity(fg.ExecutableName, fg.ExecutablePath, fg.WindowTitle);

        // Continuing the same active foreground application.
        if (_currentRecordId > 0 &&
            _currentRecordKind == ActivityKind.Active &&
            string.Equals(_currentExeName, canonicalExe, StringComparison.OrdinalIgnoreCase))
        {
            if ((nowUtc - _lastCheckpointUtc).TotalSeconds >= CheckpointSeconds)
            {
                _currentRecordId = _repository.ExtendActivityRecord(_currentRecordId, nowUtc);
                _currentCommittedEndUtc = nowUtc;
                _lastCheckpointUtc = nowUtc;
                changed = true;
            }
            return changed;
        }

        // Switching to a different application: finalize previous open record cleanly.
        if (_currentRecordId > 0)
        {
            FinalizeOpenRecordInternal(nowUtc);
            changed = true;
        }

        var app = ResolveOrUpsertCachedApp(canonicalExe, displayName, fg.ExecutablePath, nowUtc);
        if (app.IsExcluded)
        {
            return changed;
        }

        _currentSessionGroupId = Guid.NewGuid().ToString("N");
        _currentRecordKind = ActivityKind.Active;
        _currentAppId = app.Id;
        _currentExeName = app.ExecutableName;
        _currentDisplayName = app.DisplayName;
        _currentIntervalStartUtc = nowUtc;
        _lastCheckpointUtc = nowUtc;

        var initialEndUtc = nowUtc.AddMilliseconds(Math.Max(500, _settings.PollingIntervalMs));
        _currentRecordId = _repository.RecordActivityInterval(
            ActivityKind.Active,
            app.Id,
            nowUtc,
            initialEndUtc,
            _currentSessionGroupId);
        _currentCommittedEndUtc = initialEndUtc;
        return true;
    }

    private ApplicationInfo ResolveOrUpsertCachedApp(string canonicalExe, string displayName, string? executablePath, DateTime nowUtc)
    {
        if (_appCache.TryGetValue(canonicalExe, out var entry) &&
            (nowUtc - entry.LastDbSyncUtc).TotalSeconds < 60 &&
            (string.IsNullOrWhiteSpace(executablePath) || !string.IsNullOrWhiteSpace(entry.App.ExecutablePath)))
        {
            return entry.App;
        }

        var app = _repository.UpsertApplication(canonicalExe, displayName, executablePath, nowUtc);
        _appCache[canonicalExe] = (app, nowUtc);
        return app;
    }

    private void FinalizeOpenRecordInternal(DateTime endUtc)
    {
        if (_currentRecordId > 0)
        {
            var effectiveEnd = _ignoredSinceUtc.HasValue && _ignoredSinceUtc.Value < endUtc
                ? _ignoredSinceUtc.Value
                : endUtc;

            if (effectiveEnd > _currentCommittedEndUtc)
            {
                _repository.ExtendActivityRecord(_currentRecordId, effectiveEnd);
            }
            else if (effectiveEnd < _currentCommittedEndUtc)
            {
                _repository.TrimActiveRecordEnd(_currentRecordId, effectiveEnd);
            }
        }

        ResetOpenRecordCursor();
    }

    private void ResetOpenRecordCursor()
    {
        _currentRecordId = 0;
        _currentRecordKind = null;
        _currentAppId = null;
        _currentExeName = null;
        _currentDisplayName = null;
        _currentIntervalStartUtc = default;
        _currentCommittedEndUtc = default;
        _currentSessionGroupId = string.Empty;
        _ignoredSinceUtc = null;
    }

    private void EndCurrentSystemSessionInternal(string endReason, DateTime endUtc)
    {
        if (_currentSystemSessionId > 0)
        {
            _repository.EndSystemSession(_currentSystemSessionId, endReason, endUtc);
            _currentSystemSessionId = 0;
        }
    }

    private void SafePollTick()
    {
        try
        {
            PollOnce();
        }
        catch
        {
            // Keep background monitoring resilient against transient OS or process query errors.
        }
    }

    private void OnSystemSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.RemoteDisconnect:
            case SessionSwitchReason.ConsoleDisconnect:
                HandleSessionLocked();
                break;

            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.ConsoleConnect:
                HandleSessionUnlocked();
                break;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                HandleSystemSuspend();
                break;
            case PowerModes.Resume:
                HandleSystemResume();
                break;
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        var reason = e.Reason == SessionEndReasons.Logoff ? "Logoff" : "Shutdown";
        Stop(reason);
    }

    private void RaiseStatusChanged()
    {
        var handler = StatusChanged;
        if (handler is not null)
        {
            handler.Invoke(this, GetStatusSnapshot());
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop("AppExit");
    }
}
