using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ScreenTime.App.Services;
using ScreenTime.App.ViewModels;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;

namespace ScreenTime.App;

public partial class App : Application
{
    private const string MutexName = @"Local\ScreenTime_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\ScreenTime_ActivateWindow_Event_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _listenerCts;

    private ScreenTimeRepository? _repository;
    private AnalyticsService? _analytics;
    private GoalService? _goalService;
    private ExportService? _exportService;
    private WindowsStartupService? _startupService;
    private ApplicationCategoryApiService? _categoryApiService;
    private ActivityTrackingEngine? _engine;
    private WindowsForegroundEventHook? _foregroundHook;
    private TrayIconService? _trayService;
    private Timer? _backgroundGoalTimer;
    private Timer? _deferredTrimTimer;

    // On-demand UI instances: created only while the dashboard window is open,
    // and completely destroyed when minimized/closed to the system tray.
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private int _lastTabIndex;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("DispatcherUnhandledException", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                AppLogger.Error("AppDomainUnhandledException", ex);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.Error("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        _singleInstanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if event handle is unavailable.
            }

            Shutdown(0);
            return;
        }

        var database = new ScreenTimeDatabase();
        database.Initialize();

        _repository = new ScreenTimeRepository(database);
        var settings = _repository.LoadSettings();
        ThemeManager.ApplyTheme(settings.Theme);

        _analytics = new AnalyticsService(_repository);
        _goalService = new GoalService(_repository, _analytics);
        _exportService = new ExportService(_repository, _analytics);
        _startupService = new WindowsStartupService();
        _categoryApiService = new ApplicationCategoryApiService(_repository, onError: AppLogger.Error);

        _engine = new ActivityTrackingEngine(_repository, onError: AppLogger.Error);
        _trayService = new TrayIconService();

        _engine.StatusChanged += OnEngineStatusChangedForTray;
        _engine.BreakReminderTriggered += OnBreakReminderTriggered;
        _engine.ApplicationUpserted += OnApplicationUpserted;
        _categoryApiService.CategoryResolved += OnCategoryResolved;
        _goalService.GoalAlertTriggered += OnGoalAlertTriggered;

        // Event-driven foreground window hook on the WPF UI message pump for instant app-switch capture.
        _foregroundHook = new WindowsForegroundEventHook();
        _foregroundHook.ForegroundWindowChanged += (_, _) => _engine.NotifyForegroundWindowChanged();
        _foregroundHook.Start();

        _trayService.OpenRequested += (_, _) => Dispatcher.Invoke(ShowMainWindow);
        _trayService.PauseResumeRequested += (_, _) => Dispatcher.Invoke(TogglePauseResumeFromTray);
        _trayService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);

        // Lightweight background goal alert check every 30s (runs even with zero WPF windows alive).
        _backgroundGoalTimer = new Timer(_ => SafeEvaluateGoalAlerts(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30));

        StartActivationListener();

        var startMinimized = e.Args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase));

        _engine.Start(startMinimized ? "WindowsStartup" : "AppStart");

        // Non-blocking background pass to auto-categorize any previously uncategorized apps via local rules + API.
        _ = Task.Run(async () =>
        {
            try
            {
                if (_categoryApiService is not null)
                {
                    await _categoryApiService.CategorizeUncategorizedApplicationsAsync();
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("StartupCategoryBackfill", ex);
            }
        });

        if (startMinimized)
        {
            // Never instantiate MainWindow or LiveCharts2 when launching silently to tray!
            ScheduleBackgroundMemoryTrim();
        }
        else
        {
            ShowMainWindow();
        }
    }

    private void StartActivationListener()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _listenerCts = new CancellationTokenSource();
        var token = _listenerCts.Token;

        Task.Run(() =>
        {
            var handles = new[] { _activateEvent, token.WaitHandle };
            while (!token.IsCancellationRequested)
            {
                var idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    Dispatcher.Invoke(ShowMainWindow);
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    private void ShowMainWindow()
    {
        if (_isExiting || _repository is null || _engine is null || _analytics is null ||
            _goalService is null || _exportService is null || _startupService is null || _trayService is null)
        {
            return;
        }

        CancelDeferredTrim();

        if (_mainWindow is null)
        {
            _mainViewModel = new MainViewModel(
                _repository,
                _engine,
                _analytics,
                _goalService,
                _exportService,
                _startupService,
                _categoryApiService,
                _lastTabIndex);

            _mainWindow = new MainWindow(_mainViewModel, _repository);
            _mainWindow.Closed += OnMainWindowClosed;
            _mainWindow.Show();
        }
        else
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        if (_mainWindow is not null)
        {
            _mainWindow.Closed -= OnMainWindowClosed;
        }

        var shouldExitApp = _isExiting || (_mainWindow?.ExitAppOnClose ?? false);

        if (_mainViewModel is not null)
        {
            _lastTabIndex = _mainViewModel.SelectedTabIndex;
            _mainViewModel.Dispose();
            _mainViewModel = null;
        }

        _mainWindow = null;

        if (shouldExitApp)
        {
            Shutdown(0);
            return;
        }

        // Window has been completely torn down -> reclaim WPF, SkiaSharp/LiveCharts2, and SQLite pool memory.
        ScheduleBackgroundMemoryTrim();
    }

    private void ScheduleBackgroundMemoryTrim()
    {
        // Immediate idle trim once WPF finishes destroying the visual tree, plus a follow-up pass after render resources settle.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_mainWindow is null && !_isExiting)
            {
                BackgroundMemoryOptimizer.ReclaimBackgroundMemory();
            }
        });

        CancelDeferredTrim();
        _deferredTrimTimer = new Timer(_ =>
        {
            if (_mainWindow is null && !_isExiting)
            {
                BackgroundMemoryOptimizer.ReclaimBackgroundMemory();
            }
        }, null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    private void CancelDeferredTrim()
    {
        _deferredTrimTimer?.Dispose();
        _deferredTrimTimer = null;
    }

    private void TogglePauseResumeFromTray()
    {
        if (_engine is null) return;
        if (_engine.CurrentState == TrackingState.Paused)
        {
            _engine.Resume();
        }
        else
        {
            _engine.Pause();
        }
    }

    private void OnEngineStatusChangedForTray(object? sender, TrackingStatusSnapshot snap)
    {
        if (_trayService is null || _isExiting) return;

        var (tooltip, paused) = snap.State switch
        {
            TrackingState.Active => ($"ScreenTime – {snap.CurrentApplicationName ?? "Active"}", false),
            TrackingState.Idle => ("ScreenTime – Idle", false),
            TrackingState.Locked => ("ScreenTime – Locked", false),
            TrackingState.Sleeping => ("ScreenTime – Sleeping", false),
            TrackingState.Paused => ("ScreenTime – Paused", true),
            _ => ("ScreenTime", false)
        };

        Dispatcher.BeginInvoke(() => _trayService?.UpdateStatus(tooltip, paused));
    }

    private void SafeEvaluateGoalAlerts()
    {
        try
        {
            if (_isExiting || _engine is null || _repository is null || _goalService is null) return;
            _engine.FlushCurrentRecord();
            var s = _repository.LoadSettings();
            _goalService.EvaluateAlerts(DateOnly.FromDateTime(DateTime.Now), s.EnableNotifications);
        }
        catch (Exception ex)
        {
            // Keep background goal check resilient.
            AppLogger.Error("BackgroundGoalAlertCheck", ex);
        }
    }

    private void OnGoalAlertTriggered(object? sender, GoalAlertEventArgs e)
    {
        if (_isExiting) return;
        Dispatcher.BeginInvoke(() => _trayService?.ShowNotification(e.Title, e.Message, isWarning: e.IsExceeded));
    }

    private void OnBreakReminderTriggered(object? sender, BreakReminderEventArgs e)
    {
        if (_isExiting) return;
        Dispatcher.BeginInvoke(() => _trayService?.ShowNotification(e.Title, e.Message, isWarning: false));
    }

    private void OnApplicationUpserted(object? sender, ApplicationInfo app)
    {
        if (_isExiting) return;
        _categoryApiService?.QueueBackgroundLookupIfNeeded(app);
    }

    private void OnCategoryResolved(object? sender, CategoryResolvedEventArgs e)
    {
        if (_isExiting) return;
        _engine?.InvalidateApplicationCache();
    }

    public void ExitApplication()
    {
        _isExiting = true;
        CancelDeferredTrim();

        if (_mainWindow is not null)
        {
            _mainWindow.ExitAppOnClose = true;
            _mainWindow.Close();
        }
        else
        {
            Shutdown(0);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isExiting = true;
        CancelDeferredTrim();
        _backgroundGoalTimer?.Dispose();
        _listenerCts?.Cancel();
        _activateEvent?.Dispose();
        _foregroundHook?.Dispose();

        if (_engine is not null)
        {
            _engine.StatusChanged -= OnEngineStatusChangedForTray;
            _engine.BreakReminderTriggered -= OnBreakReminderTriggered;
            _engine.ApplicationUpserted -= OnApplicationUpserted;
            _engine.Dispose();
        }

        if (_categoryApiService is not null)
        {
            _categoryApiService.CategoryResolved -= OnCategoryResolved;
            _categoryApiService.Dispose();
        }

        if (_goalService is not null)
        {
            _goalService.GoalAlertTriggered -= OnGoalAlertTriggered;
        }

        _mainViewModel?.Dispose();
        _trayService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
