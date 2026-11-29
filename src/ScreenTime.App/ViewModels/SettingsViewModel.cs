using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScreenTime.App.Services;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Services;
using ScreenTime.Core.Tracking;

namespace ScreenTime.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly ActivityTrackingEngine _engine;
    private readonly WindowsStartupService _startupService;
    private readonly Action _onSettingsApplied;

    [ObservableProperty] private int _idleThresholdMinutes = 5;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _minimizeToTray = true;
    [ObservableProperty] private bool _enableNotifications = true;
    [ObservableProperty] private bool _isDarkTheme = true;
    [ObservableProperty] private string _newExcludedExe = string.Empty;
    [ObservableProperty] private string _databasePath = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<string> CustomExclusions { get; } = new();
    public string BuiltInExclusionsSummary { get; } = string.Join(", ", ApplicationNameResolver.BuiltInIgnoredExecutables.OrderBy(x => x));

    public SettingsViewModel(
        ScreenTimeRepository repository,
        ActivityTrackingEngine engine,
        WindowsStartupService startupService,
        Action onSettingsApplied)
    {
        _repository = repository;
        _engine = engine;
        _startupService = startupService;
        _onSettingsApplied = onSettingsApplied;
        DatabasePath = _repository.DatabasePath;
    }

    public void Load()
    {
        var s = _repository.LoadSettings();
        IdleThresholdMinutes = Math.Clamp((int)Math.Round(s.IdleThresholdSeconds / 60.0), 1, 60);
        StartWithWindows = _startupService.IsEnabled() || s.StartWithWindows;
        MinimizeToTray = s.MinimizeToTray;
        EnableNotifications = s.EnableNotifications;
        IsDarkTheme = !string.Equals(s.Theme, "Light", StringComparison.OrdinalIgnoreCase);

        CustomExclusions.Clear();
        foreach (var ex in s.CustomExcludedExecutables)
        {
            CustomExclusions.Add(ex);
        }
    }

    [RelayCommand]
    private void AddExclusion()
    {
        if (string.IsNullOrWhiteSpace(NewExcludedExe)) return;
        var norm = ScreenTimeRepository.NormalizeExecutable(NewExcludedExe);
        if (!CustomExclusions.Contains(norm, StringComparer.OrdinalIgnoreCase))
        {
            CustomExclusions.Add(norm);
        }
        NewExcludedExe = string.Empty;
        SaveSettings();
    }

    [RelayCommand]
    private void RemoveExclusion(object? param)
    {
        if (param is string exe)
        {
            CustomExclusions.Remove(exe);
            SaveSettings();
        }
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var theme = IsDarkTheme ? "Dark" : "Light";
        var updated = new AppSettings
        {
            IdleThresholdSeconds = Math.Clamp(IdleThresholdMinutes, 1, 60) * 60,
            PollingIntervalMs = 1000,
            StartWithWindows = StartWithWindows,
            MinimizeToTray = MinimizeToTray,
            EnableNotifications = EnableNotifications,
            Theme = theme,
            CustomExcludedExecutables = CustomExclusions.ToList(),
            MergeShortGapSeconds = 3
        };

        _repository.SaveSettings(updated);
        _engine.ApplySettings(updated);
        _startupService.SetEnabled(StartWithWindows);
        ThemeManager.ApplyTheme(theme);

        StatusMessage = $"Settings saved at {DateTime.Now:HH:mm:ss}.";
        _onSettingsApplied();
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
    }

    [RelayCommand]
    private void ClearAllData()
    {
        var result = MessageBox.Show(
            "This will permanently delete all recorded screen time history, system sessions, and application limits stored locally.\n\nAre you sure you want to continue?",
            "Clear All ScreenTime Data",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            _engine.Pause();
            _repository.ClearAllHistory();
            _engine.InvalidateApplicationCache();
            _engine.Resume();
            StatusMessage = "All local tracking history cleared.";
            _onSettingsApplied();
        }
    }
}
