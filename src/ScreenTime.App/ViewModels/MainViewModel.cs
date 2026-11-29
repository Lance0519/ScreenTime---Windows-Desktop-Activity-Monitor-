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
    private readonly DispatcherTimer _uiRefreshTimer;
    private readonly DispatcherTimer _statusClockTimer;
    private bool _isUiVisible = true;
    private bool _disposed;

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private object? _currentViewModel;
    [ObservableProperty] private string _pageTitle = "Dashboard";
    [ObservableProperty] private string _pageSubtitle = DateTime.Now.ToString("dddd, MMMM d, yyyy");
    [ObservableProperty] private ThemeDefinition _selectedTheme = ThemeManager.Current;

    public IReadOnlyList<ThemeDefinition> AvailableThemes => ThemeManager.AvailableThemes;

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
        int initialTabIndex = 0)
    {
        _repository = repository;
        _engine = engine;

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

        SyncSelectedTheme();

        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.DataUpdated += OnEngineDataUpdated;

        _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _uiRefreshTimer.Tick += (_, _) => RefreshVisibleTab();
        _uiRefreshTimer.Start();

        _statusClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusClockTimer.Tick += (_, _) => UpdateLiveStatus(_engine.GetStatusSnapshot());
        _statusClockTimer.Start();

        _selectedTabIndex = Math.Clamp(initialTabIndex, 0, 4);
        ApplySelectedTab(_selectedTabIndex);
        UpdateLiveStatus(_engine.GetStatusSnapshot());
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
        ApplySelectedTab(value);
    }

    private void ApplySelectedTab(int value)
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

        CurrentViewModel = value switch
        {
            0 => Dashboard,
            1 => AppHistory,
            2 => Reports,
            3 => Goals,
            4 => Settings,
            _ => Dashboard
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

    partial void OnSelectedThemeChanged(ThemeDefinition value)
    {
        if (value is null || string.Equals(value.Key, ThemeManager.CurrentTheme, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var s = _repository.LoadSettings();
        s.Theme = value.Key;
        _repository.SaveSettings(s);
        ThemeManager.ApplyTheme(value.Key);
        Settings.SyncSelectedTheme(value.Key);
        RefreshVisibleTab();
    }

    [RelayCommand]
    private void RefreshNow()
    {
        RefreshVisibleTab();
        UpdateLiveStatus(_engine.GetStatusSnapshot());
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
        RefreshVisibleTab();
    }

    private void RefreshVisibleTab()
    {
        if (!_isUiVisible || _disposed) return;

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

    private void OnSettingsApplied()
    {
        SyncSelectedTheme();
        RefreshVisibleTab();
    }

    private void SyncSelectedTheme()
    {
        SelectedTheme = ThemeManager.Current;
    }

    private void OnEngineStatusChanged(object? sender, TrackingStatusSnapshot snapshot)
    {
        if (_disposed || !_isUiVisible) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) UpdateLiveStatus(snapshot);
        });
    }

    private void OnEngineDataUpdated(object? sender, EventArgs e)
    {
        if (_disposed || !_isUiVisible) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshVisibleTab);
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
                break;

            case TrackingState.Idle:
                TrackingStatusText = "User Idle";
                TrackingStatusColor = "#F59E0B";
                CurrentAppLabel = "Inactive";
                CurrentSessionElapsedText = FormatStopwatch(snap.CurrentIdleElapsed);
                break;

            case TrackingState.Locked:
                TrackingStatusText = "Screen Locked";
                TrackingStatusColor = "#6366F1";
                CurrentAppLabel = "Paused while locked";
                CurrentSessionElapsedText = "—";
                break;

            case TrackingState.Paused:
                TrackingStatusText = "Paused";
                TrackingStatusColor = "#64748B";
                CurrentAppLabel = "Tracking paused";
                CurrentSessionElapsedText = "—";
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
        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.DataUpdated -= OnEngineDataUpdated;

        // Release chart series, paints, and observable collections immediately for GC.
        CurrentViewModel = null;
        Dashboard.HourlySeries = [];
        Dashboard.BreakdownSeries = [];
        Dashboard.TrendSeries = [];
        Dashboard.WeeklySeries = [];
        Dashboard.TopApplications.Clear();

        AppHistory.DetailSeries = [];
        AppHistory.Applications.Clear();
        AppHistory.RecentSessions.Clear();
        AppHistory.ComparisonRows.Clear();

        Reports.ReportSeries = [];
        Reports.PeriodTopApps.Clear();
        Reports.SystemSessions.Clear();
    }
}
