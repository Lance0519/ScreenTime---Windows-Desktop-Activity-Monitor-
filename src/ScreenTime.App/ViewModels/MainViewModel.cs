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
    private readonly ApplicationCategoryApiService? _categoryApiService;
    private readonly DispatcherTimer _uiRefreshTimer;
    private readonly DispatcherTimer _statusClockTimer;
    private readonly DispatcherTimer _toastTimer;
    private bool _isUiVisible = true;
    private bool _disposed;
    private int _categoryRefreshQueued;

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private object? _currentViewModel;
    [ObservableProperty] private string _pageTitle = "Dashboard";
    [ObservableProperty] private string _pageSubtitle = DateTime.Now.ToString("dddd, MMMM d, yyyy");
    [ObservableProperty] private ThemeDefinition _selectedTheme = ThemeManager.Current;

    // Non-intrusive floating toast feedback
    [ObservableProperty] private string _toastMessage = string.Empty;
    [ObservableProperty] private bool _isToastVisible;

    public IReadOnlyList<ThemeDefinition> AvailableThemes => ThemeManager.AvailableThemes;

    // Live sidebar tracking indicator
    [ObservableProperty] private string _trackingStatusText = "Tracking Active";
    [ObservableProperty] private string _trackingStatusColor = "#15803D";
    [ObservableProperty] private string _currentAppLabel = "Detecting...";
    [ObservableProperty] private string _currentSessionElapsedText = "0m 00s";
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _pauseResumeLabel = "Pause Tracking";

    public DashboardViewModel Dashboard { get; }
    public AppHistoryViewModel AppHistory { get; }
    public ReportsViewModel Reports { get; }
    public GoalsViewModel Goals { get; }
    public SettingsViewModel Settings { get; }
    public WhatsNewViewModel WhatsNew { get; }

    public MainViewModel(
        ScreenTimeRepository repository,
        ActivityTrackingEngine engine,
        AnalyticsService analytics,
        GoalService goalService,
        ExportService exportService,
        WindowsStartupService startupService,
        ApplicationCategoryApiService? categoryApiService = null,
        int initialTabIndex = 0)
    {
        _repository = repository;
        _engine = engine;
        _categoryApiService = categoryApiService;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };

        Dashboard = new DashboardViewModel(
            repository,
            analytics,
            goalService,
            onSelectApp: OpenAppInHistory,
            onSelectCategory: OpenCategoryInHistory,
            onOpenGoals: () => SelectedTabIndex = 3);

        AppHistory = new AppHistoryViewModel(
            repository,
            analytics,
            categoryApiService: categoryApiService,
            onSetLimitForApp: OpenGoalForApp,
            onAppExcluded: OnAppExcludedFromHistory,
            onCategoryChanged: OnCategoryChangedFromHistory,
            notifyToast: ShowToast);

        Reports = new ReportsViewModel(repository, analytics, exportService, ShowToast);
        Goals = new GoalsViewModel(repository, goalService, engine, ShowToast);
        Settings = new SettingsViewModel(repository, engine, startupService, OnSettingsApplied, categoryApiService, ShowToast);
        WhatsNew = new WhatsNewViewModel();

        SyncSelectedTheme();

        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.DataUpdated += OnEngineDataUpdated;
        _engine.BreakReminderTriggered += OnBreakReminderTriggered;
        if (_categoryApiService is not null)
        {
            _categoryApiService.CategoryResolved += OnCategoryResolvedByApi;
        }

        _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _uiRefreshTimer.Tick += (_, _) => RefreshVisibleTab();
        _uiRefreshTimer.Start();

        _statusClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusClockTimer.Tick += (_, _) => UpdateLiveStatus(_engine.GetStatusSnapshot());
        _statusClockTimer.Start();

        _selectedTabIndex = Math.Clamp(initialTabIndex, 0, 5);
        ApplySelectedTab(_selectedTabIndex);
        UpdateLiveStatus(_engine.GetStatusSnapshot());
    }

    public void ShowToast(string message)
    {
        if (_disposed || string.IsNullOrWhiteSpace(message)) return;
        ToastMessage = message;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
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
            _toastTimer.Stop();
            IsToastVisible = false;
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
            5 => "Release Notes",
            _ => "Dashboard"
        };
        PageSubtitle = value switch
        {
            0 => $"Live overview · {DateTime.Now:dddd, MMMM d, yyyy}",
            1 => "Explore per-application history, categories, search, sort, and compare days",
            2 => "Daily, weekly, and monthly summaries with system session logs",
            3 => "Personal daily screen time targets, break reminders, and per-app limits",
            4 => "Themes, tracking behavior, startup, exclusions, and local storage",
            5 => "Release history, new features, and recent improvements",
            _ => string.Empty
        };

        CurrentViewModel = value switch
        {
            0 => Dashboard,
            1 => AppHistory,
            2 => Reports,
            3 => Goals,
            4 => Settings,
            5 => WhatsNew,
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
        UpdateLiveStatus(_engine.GetStatusSnapshot());
        RefreshVisibleTab();
        ShowToast($"Theme set to {value.DisplayName}");
    }

    [RelayCommand]
    private void RefreshNow()
    {
        RefreshVisibleTab();
        UpdateLiveStatus(_engine.GetStatusSnapshot());
        ShowToast("Refreshed");
    }

    [RelayCommand]
    public void TogglePauseResume()
    {
        if (_engine.CurrentState == TrackingState.Paused)
        {
            _engine.Resume();
            ShowToast("Tracking resumed");
        }
        else
        {
            _engine.Pause();
            ShowToast("Tracking paused");
        }
        UpdateLiveStatus(_engine.GetStatusSnapshot());
    }

    private void OpenAppInHistory(long applicationId)
    {
        SelectedTabIndex = 1;
        AppHistory.FocusApplication(applicationId);
    }

    private void OpenCategoryInHistory(string category)
    {
        SelectedTabIndex = 1;
        AppHistory.FocusCategory(category);
    }

    private void OnCategoryChangedFromHistory()
    {
        _engine.InvalidateApplicationCache();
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
        ShowToast("Application excluded from tracking");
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
        UpdateLiveStatus(_engine.GetStatusSnapshot());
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

    private void OnCategoryResolvedByApi(object? sender, CategoryResolvedEventArgs e)
    {
        if (_disposed || !_isUiVisible) return;
        if (Interlocked.Exchange(ref _categoryRefreshQueued, 1) == 1) return;

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _categoryRefreshQueued, 0);
            if (_disposed || !_isUiVisible) return;
            // Only refresh category-bearing tabs so unsaved inputs in Settings/Goals are never overwritten.
            if (SelectedTabIndex is 0 or 1)
            {
                RefreshVisibleTab();
            }
        });
    }

    private void OnBreakReminderTriggered(object? sender, BreakReminderEventArgs e)
    {
        if (_disposed || !_isUiVisible) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                ShowToast($"{e.Title} — {e.Message}");
            }
        });
    }

    private void UpdateLiveStatus(TrackingStatusSnapshot snap)
    {
        var theme = ThemeManager.Current;
        IsPaused = snap.State == TrackingState.Paused;
        PauseResumeLabel = IsPaused ? "Resume Tracking" : "Pause Tracking";

        switch (snap.State)
        {
            case TrackingState.Active:
                TrackingStatusText = "Tracking Active";
                TrackingStatusColor = theme.StatusGoodHex;
                CurrentAppLabel = snap.CurrentApplicationName ?? "Desktop";
                CurrentSessionElapsedText = FormatStopwatch(snap.CurrentSessionElapsed);
                break;

            case TrackingState.Idle:
                TrackingStatusText = "User Idle";
                TrackingStatusColor = theme.StatusWarnHex;
                CurrentAppLabel = "Inactive";
                CurrentSessionElapsedText = FormatStopwatch(snap.CurrentIdleElapsed);
                break;

            case TrackingState.Locked:
                TrackingStatusText = "Screen Locked";
                TrackingStatusColor = theme.PreviewAccentHex;
                CurrentAppLabel = "Paused while locked";
                CurrentSessionElapsedText = "—";
                break;

            case TrackingState.Paused:
                TrackingStatusText = "Paused";
                TrackingStatusColor = theme.StatusMutedHex;
                CurrentAppLabel = "Tracking paused";
                CurrentSessionElapsedText = "—";
                break;

            default:
                TrackingStatusText = snap.State.ToString();
                TrackingStatusColor = theme.StatusMutedHex;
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
        _toastTimer.Stop();
        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.DataUpdated -= OnEngineDataUpdated;
        _engine.BreakReminderTriggered -= OnBreakReminderTriggered;
        if (_categoryApiService is not null)
        {
            _categoryApiService.CategoryResolved -= OnCategoryResolvedByApi;
        }

        CurrentViewModel = null;
        Dashboard.HourlySeries = [];
        Dashboard.BreakdownSeries = [];
        Dashboard.TrendSeries = [];
        Dashboard.WeeklySeries = [];
        Dashboard.TopApplications.Clear();
        Dashboard.BreakdownLegend.Clear();

        AppHistory.DetailSeries = [];
        AppHistory.Applications.Clear();
        AppHistory.RecentSessions.Clear();
        AppHistory.ComparisonRows.Clear();

        Reports.ReportSeries = [];
        Reports.PeriodTopApps.Clear();
        Reports.SystemSessions.Clear();
    }
}
