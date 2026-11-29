using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;

namespace ScreenTime.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ScreenTimeRepository _repository;
    private readonly ActivityTrackingEngine _engine;
    private readonly GoalService _goalService;
    private readonly TrayIconService _trayService;
    private readonly DispatcherTimer _uiRefreshTimer;
    private readonly DispatcherTimer _statusClockTimer;
    private readonly DispatcherTimer _backgroundAlertTimer;
    private bool _isUiVisible = true;
    private bool _disposed;

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _pageTitle = "Dashboard";
    [ObservableProperty] private string _pageSubtitle = DateTime.Now.ToString("dddd, MMMM d, yyyy");
    [ObservableProperty] private string _themeToggleLabel = "Light Mode";

    // Live sidebar tracking indicator
    [ObservableProperty] private string _trackingStatusText = "Tracking Active";
    [ObservableProperty] private string _trackingStatusColor = "#10B981";
    [ObservableProperty] private string _currentAppLabel = "Detecting...";
    [ObservableProperty] private string _currentSessionElapsedText = "0m 00s";
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _pauseResumeLabel = "Pause Tracking";

    public DashboardViewModel Dashboard { get; }
    public AppHistoryViewModel AppHistory { get; }
    public ReportsViewModel Reports { get; }
    public GoalsViewModel Goals { get; }
    public SettingsViewModel Settings { get; }

    public MainViewModel(
        ScreenTimeRepository repository,
        ActivityTrackingEngine engine,
        AnalyticsService analytics,
        GoalService goalService,
        ExportService exportService,
        WindowsStartupService startupService,
        TrayIconService trayService)
    {
        _repository = repository;
        _engine = engine;
        _goalService = goalService;
        _trayService = trayService;

        Dashboard = new DashboardViewModel(
            repository,
            analytics,
            goalService,
            onSelectApp: OpenAppInHistory,
            onOpenGoals: () => SelectedTabIndex = 3);

        AppHistory = new AppHistoryViewModel(
            repository,
            analytics,
            onSetLimitForApp: OpenGoalForApp,
            onAppExcluded: OnAppExcludedFromHistory);

        Reports = new ReportsViewModel(repository, analytics, exportService);
        Goals = new GoalsViewModel(repository, goalService);
        Settings = new SettingsViewModel(repository, engine, startupService, OnSettingsApplied);

        Settings.Load();
        SyncThemeButtonLabel();

        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.DataUpdated += OnEngineDataUpdated;
        _goalService.GoalAlertTriggered += OnGoalAlertTriggered;

        // UI timers run ONLY while the main window is visible -> near-zero CPU/GPU when minimized to tray!
        _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _uiRefreshTimer.Tick += (_, _) => RefreshVisibleTab();
        _uiRefreshTimer.Start();

        _statusClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusClockTimer.Tick += (_, _) => UpdateLiveStatus(_engine.GetStatusSnapshot());
        _statusClockTimer.Start();

        // Lightweight background goal evaluator keeps notifications working even while minimized to tray.
        _backgroundAlertTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _backgroundAlertTimer.Tick += (_, _) => EvaluateGoalAlerts();
        _backgroundAlertTimer.Start();

        RefreshAll();
    }

    public void SetUiVisible(bool isVisible)
    {
        if (_disposed || _isUiVisible == isVisible) return;
        _isUiVisible = isVisible;

        if (isVisible)
        {
            _uiRefreshTimer.Start();
            _statusClockTimer.Start();
            RefreshVisibleTab();
            UpdateLiveStatus(_engine.GetStatusSnapshot());
        }
        else
        {
            _uiRefreshTimer.Stop();
            _statusClockTimer.Stop();
        }
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        PageTitle = value switch
        {
            0 => "Dashboard",
            1 => "Application History",
            2 => "Usage Reports",
            3 => "Screen Time Goals",
            4 => "Settings",
            _ => "Dashboard"
        };
        PageSubtitle = value switch
        {
            0 => $"Live overview · {DateTime.Now:dddd, MMMM d, yyyy}",
            1 => "Explore per-application history, search, sort, and compare days",
            2 => "Daily, weekly, and monthly summaries with system session logs",
            3 => "Personal daily screen time targets and per-app limits",
            4 => "Tracking behavior, startup, exclusions, and local storage",
            _ => string.Empty
        };

        RefreshVisibleTab();
    }

    [RelayCommand]
    private void Navigate(object? tabIndex)
    {
        if (tabIndex is string s && int.TryParse(s, out var idx))
        {
            SelectedTabIndex = idx;
        }
        else if (tabIndex is int i)
        {
            SelectedTabIndex = i;
        }
    }

    [RelayCommand]
    private void RefreshNow()
    {
        RefreshVisibleTab();
        UpdateLiveStatus(_engine.GetStatusSnapshot());
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        var nextTheme = ThemeManager.IsDark ? "Light" : "Dark";
        var s = _repository.LoadSettings();
        s.Theme = nextTheme;
        _repository.SaveSettings(s);
        ThemeManager.ApplyTheme(nextTheme);
        Settings.Load();
        SyncThemeButtonLabel();
        RefreshAll();
    }

    [RelayCommand]
    public void TogglePauseResume()
    {
        if (_engine.CurrentState == TrackingState.Paused)
        {
            _engine.Resume();
        }
        else
        {
            _engine.Pause();
        }
        UpdateLiveStatus(_engine.GetStatusSnapshot());
    }

    public void RefreshAll()
    {
        _engine.FlushCurrentRecord();
        Dashboard.Refresh();
        AppHistory.Refresh();
        Reports.Refresh();
        Goals.Refresh();
        UpdateLiveStatus(_engine.GetStatusSnapshot());
    }

    private void OpenAppInHistory(long applicationId)
    {
        SelectedTabIndex = 1;
        AppHistory.FocusApplication(applicationId);
    }

    private void OpenGoalForApp(long applicationId)
    {
        SelectedTabIndex = 3;
        Goals.Refresh();
        var match = Goals.AvailableApplications.FirstOrDefault(a => a.Id == applicationId);
        if (match is not null)
        {
            Goals.SelectedApplicationForLimit = match;
        }
    }

    private void OnAppExcludedFromHistory()
    {
        _engine.ApplySettings(_repository.LoadSettings());
        Settings.Load();
        Dashboard.Refresh();
    }

    private void RefreshVisibleTab()
    {
        if (!_isUiVisible) return;

        _engine.FlushCurrentRecord();
        switch (SelectedTabIndex)
        {
            case 0: Dashboard.Refresh(); break;
            case 1: AppHistory.Refresh(); break;
            case 2: Reports.Refresh(); break;
            case 3: Goals.Refresh(); break;
            case 4: Settings.Load(); break;
        }
    }

    private void EvaluateGoalAlerts()
    {
        _engine.FlushCurrentRecord();
        var s = _repository.LoadSettings();
        _goalService.EvaluateAlerts(DateOnly.FromDateTime(DateTime.Now), s.EnableNotifications);
    }

    private void OnSettingsApplied()
    {
        SyncThemeButtonLabel();
        RefreshAll();
    }

    private void SyncThemeButtonLabel()
    {
        ThemeToggleLabel = ThemeManager.IsDark ? "☀ Light" : "☾ Dark";
    }

    private void OnEngineStatusChanged(object? sender, TrackingStatusSnapshot snapshot)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => UpdateLiveStatus(snapshot));
    }

    private void OnEngineDataUpdated(object? sender, EventArgs e)
    {
        if (!_isUiVisible) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshVisibleTab);
    }

    private void OnGoalAlertTriggered(object? sender, GoalAlertEventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            _trayService.ShowNotification(e.Title, e.Message, isWarning: e.IsExceeded));
    }

    private void UpdateLiveStatus(TrackingStatusSnapshot snap)
    {
        IsPaused = snap.State == TrackingState.Paused;
        PauseResumeLabel = IsPaused ? "Resume Tracking" : "Pause Tracking";

        switch (snap.State)
        {
            case TrackingState.Active:
                TrackingStatusText = "Tracking Active";
                TrackingStatusColor = "#10B981";
                CurrentAppLabel = snap.CurrentApplicationName ?? "Desktop";
                CurrentSessionElapsedText = FormatStopwatch(snap.CurrentSessionElapsed);
                _trayService.UpdateStatus($"ScreenTime – {CurrentAppLabel}", isPaused: false);
                break;

            case TrackingState.Idle:
                TrackingStatusText = "User Idle";
                TrackingStatusColor = "#F59E0B";
                CurrentAppLabel = "Inactive";
                CurrentSessionElapsedText = FormatStopwatch(snap.CurrentIdleElapsed);
                _trayService.UpdateStatus("ScreenTime – Idle", isPaused: false);
                break;

            case TrackingState.Locked:
                TrackingStatusText = "Screen Locked";
                TrackingStatusColor = "#6366F1";
                CurrentAppLabel = "Paused while locked";
                CurrentSessionElapsedText = "—";
                _trayService.UpdateStatus("ScreenTime – Locked", isPaused: false);
                break;

            case TrackingState.Paused:
                TrackingStatusText = "Paused";
                TrackingStatusColor = "#64748B";
                CurrentAppLabel = "Tracking paused";
                CurrentSessionElapsedText = "—";
                _trayService.UpdateStatus("ScreenTime – Paused", isPaused: true);
                break;

            default:
                TrackingStatusText = snap.State.ToString();
                TrackingStatusColor = "#64748B";
                CurrentAppLabel = "Standby";
                CurrentSessionElapsedText = "—";
                break;
        }
    }

    private static string FormatStopwatch(TimeSpan t)
    {
        if (t.TotalHours >= 1)
        {
            return $"{(int)t.TotalHours}h {t.Minutes:00}m {t.Seconds:00}s";
        }
        return $"{t.Minutes}m {t.Seconds:00}s";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _uiRefreshTimer.Stop();
        _statusClockTimer.Stop();
        _backgroundAlertTimer.Stop();
        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.DataUpdated -= OnEngineDataUpdated;
        _goalService.GoalAlertTriggered -= OnGoalAlertTriggered;
    }
}
