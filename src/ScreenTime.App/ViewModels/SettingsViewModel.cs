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

public sealed partial class ThemeSwatchVm : ObservableObject
{
    public required ThemeDefinition Definition { get; init; }
    public string Key => Definition.Key;
    public string DisplayName => Definition.DisplayName;
    public string Description => Definition.Description;
    public string PreviewCanvasHex => Definition.PreviewCanvasHex;
    public string PreviewCardHex => Definition.PreviewCardHex;
    public string PreviewAccentHex => Definition.PreviewAccentHex;
    public string PreviewSecondaryHex => Definition.PreviewSecondaryHex;
    public string PreviewTextHex => Definition.PreviewTextHex;

    [ObservableProperty] private bool _isSelected;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly ScreenTimeRepository _repository;
    private readonly ActivityTrackingEngine _engine;
    private readonly WindowsStartupService _startupService;
    private readonly Action _onSettingsApplied;
    private readonly ApplicationCategoryApiService? _categoryApiService;
    private readonly Action<string>? _notifyToast;

    [ObservableProperty] private int _idleThresholdMinutes = 5;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _minimizeToTray = true;
    [ObservableProperty] private bool _enableNotifications = true;
    [ObservableProperty] private bool _enableOnlineCategoryLookup = true;
    [ObservableProperty] private bool _isAutoCategorizing;
    [ObservableProperty] private string _selectedThemeKey = "Light";
    [ObservableProperty] private string _newExcludedExe = string.Empty;
    [ObservableProperty] private string _databasePath = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<ThemeSwatchVm> ThemeOptions { get; } = new();
    public ObservableCollection<string> CustomExclusions { get; } = new();
    public string BuiltInExclusionsSummary { get; } = string.Join(", ", ApplicationNameResolver.BuiltInIgnoredExecutables.OrderBy(x => x));

    public SettingsViewModel(
        ScreenTimeRepository repository,
        ActivityTrackingEngine engine,
        WindowsStartupService startupService,
        Action onSettingsApplied,
        ApplicationCategoryApiService? categoryApiService = null,
        Action<string>? notifyToast = null)
    {
        _repository = repository;
        _engine = engine;
        _startupService = startupService;
        _onSettingsApplied = onSettingsApplied;
        _categoryApiService = categoryApiService;
        _notifyToast = notifyToast;
        DatabasePath = _repository.DatabasePath;

        foreach (var def in ThemeManager.AvailableThemes)
        {
            ThemeOptions.Add(new ThemeSwatchVm
            {
                Definition = def,
                IsSelected = string.Equals(def.Key, ThemeManager.CurrentTheme, StringComparison.OrdinalIgnoreCase)
            });
        }
    }

    public void Load()
    {
        var s = _repository.LoadSettings();
        IdleThresholdMinutes = Math.Clamp((int)Math.Round(s.IdleThresholdSeconds / 60.0), 1, 60);
        StartWithWindows = _startupService.IsEnabled();
        MinimizeToTray = s.MinimizeToTray;
        EnableNotifications = s.EnableNotifications;
        EnableOnlineCategoryLookup = s.EnableOnlineCategoryLookup;
        SyncSelectedTheme(s.Theme);

        CustomExclusions.Clear();
        foreach (var ex in s.CustomExcludedExecutables)
        {
            CustomExclusions.Add(ex);
        }
    }

    public void SyncSelectedTheme(string themeKey)
    {
        var resolved = ThemeManager.Resolve(themeKey).Key;
        SelectedThemeKey = resolved;
        foreach (var opt in ThemeOptions)
        {
            opt.IsSelected = string.Equals(opt.Key, resolved, StringComparison.OrdinalIgnoreCase);
        }
    }

    [RelayCommand]
    private void SelectTheme(object? param)
    {
        if (param is not string key) return;
        SyncSelectedTheme(key);
        ThemeManager.ApplyTheme(SelectedThemeKey);

        var current = _repository.LoadSettings();
        current.Theme = SelectedThemeKey;
        _repository.SaveSettings(current);

        StatusMessage = $"Switched theme to {ThemeManager.Current.DisplayName}.";
        _notifyToast?.Invoke($"Theme set to {ThemeManager.Current.DisplayName}");
        _onSettingsApplied();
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
        var existing = _repository.LoadSettings();
        var updated = new AppSettings
        {
            IdleThresholdSeconds = Math.Clamp(IdleThresholdMinutes, 1, 60) * 60,
            PollingIntervalMs = existing.PollingIntervalMs,
            StartWithWindows = StartWithWindows,
            MinimizeToTray = MinimizeToTray,
            EnableNotifications = EnableNotifications,
            Theme = SelectedThemeKey,
            CustomExcludedExecutables = CustomExclusions.ToList(),
            MergeShortGapSeconds = existing.MergeShortGapSeconds,
            BreakReminderEnabled = existing.BreakReminderEnabled,
            BreakReminderIntervalMinutes = existing.BreakReminderIntervalMinutes,
            BreakResetIdleMinutes = existing.BreakResetIdleMinutes,
            BreakReminderMessage = existing.BreakReminderMessage,
            EnableOnlineCategoryLookup = EnableOnlineCategoryLookup
        };

        _repository.SaveSettings(updated);
        _engine.ApplySettings(updated);
        _startupService.SetEnabled(StartWithWindows);
        ThemeManager.ApplyTheme(SelectedThemeKey);

        StatusMessage = $"Settings saved at {DateTime.Now:HH:mm:ss}.";
        _notifyToast?.Invoke("Settings saved");
        _onSettingsApplied();
    }

    [RelayCommand]
    private async Task RecategorizeNowAsync()
    {
        if (_categoryApiService is null || IsAutoCategorizing) return;

        IsAutoCategorizing = true;
        StatusMessage = "Re-categorizing uncategorized apps via local rules and online APIs...";
        try
        {
            var summary = await _categoryApiService.CategorizeUncategorizedApplicationsAsync(forceRefresh: true);
            _engine.InvalidateApplicationCache();
            StatusMessage = summary.TotalUpdatedCount > 0
                ? $"Categorized {summary.TotalUpdatedCount} app(s) ({summary.LocalUpdatedCount} local, {summary.ApiUpdatedCount} via API)."
                : summary.NetworkErrorCount > 0
                    ? "Online category lookup unavailable — check your internet connection."
                    : "All uncategorized applications checked — no new matches found.";
            _notifyToast?.Invoke(StatusMessage);
            _onSettingsApplied();
        }
        catch (Exception ex)
        {
            AppLogger.Error("SettingsViewModel.RecategorizeNowAsync", ex);
            StatusMessage = "Online category lookup failed — check your internet connection.";
            _notifyToast?.Invoke("Online category lookup failed");
        }
        finally
        {
            IsAutoCategorizing = false;
        }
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
