using System.Threading;
using System.Windows;
using ScreenTime.App.Services;
using ScreenTime.App.ViewModels;
using ScreenTime.Core.Data;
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
    private ActivityTrackingEngine? _engine;
    private WindowsForegroundEventHook? _foregroundHook;
    private TrayIconService? _trayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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

        var analytics = new AnalyticsService(_repository);
        var goalService = new GoalService(_repository, analytics);
        var exportService = new ExportService(_repository, analytics);
        var startupService = new WindowsStartupService();

        _engine = new ActivityTrackingEngine(_repository);
        _trayService = new TrayIconService();
        _mainViewModel = new MainViewModel(
            _repository,
            _engine,
            analytics,
            goalService,
            exportService,
            startupService,
            _trayService);

        _mainWindow = new MainWindow(_mainViewModel, _repository);

        // Event-driven foreground window hook on the WPF UI message pump for instant app-switch capture.
        _foregroundHook = new WindowsForegroundEventHook();
        _foregroundHook.ForegroundWindowChanged += (_, _) => _engine.NotifyForegroundWindowChanged();
        _foregroundHook.Start();

        _trayService.OpenRequested += (_, _) => Dispatcher.Invoke(ShowMainWindow);
        _trayService.PauseResumeRequested += (_, _) => Dispatcher.Invoke(() => _mainViewModel.TogglePauseResume());
        _trayService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);

        StartActivationListener();

        var startMinimized = e.Args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase));

        _engine.Start(startMinimized ? "WindowsStartup" : "AppStart");

        if (startMinimized)
        {
            _mainViewModel.SetUiVisible(false);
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
        if (_mainWindow is null) return;

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    public void ExitApplication()
    {
        if (_mainWindow is not null)
        {
            _mainWindow.AllowExit = true;
            _mainWindow.Close();
        }

        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _listenerCts?.Cancel();
        _activateEvent?.Dispose();
        _foregroundHook?.Dispose();
        _mainViewModel?.Dispose();
        _engine?.Dispose();
        _trayService?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
