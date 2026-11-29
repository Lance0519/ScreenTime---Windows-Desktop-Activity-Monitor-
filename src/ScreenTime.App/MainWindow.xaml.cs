using System.ComponentModel;
using System.Windows;
using ScreenTime.App.Services;
using ScreenTime.App.ViewModels;
using ScreenTime.Core.Data;

namespace ScreenTime.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ScreenTimeRepository _repository;

    public bool ExitAppOnClose { get; set; }

    public MainWindow(MainViewModel viewModel, ScreenTimeRepository repository)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _repository = repository;
        DataContext = viewModel;

        IsVisibleChanged += (_, _) => UpdateUiActivityState();
        StateChanged += (_, _) => UpdateUiActivityState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowChromeHelper.ApplyTitleBarTheme(this, ThemeManager.Current);
    }

    private void UpdateUiActivityState()
    {
        var active = IsVisible && WindowState != WindowState.Minimized;
        _viewModel.SetUiVisible(active);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ExitAppOnClose)
        {
            var settings = _repository.LoadSettings();
            if (!settings.MinimizeToTray)
            {
                // User opted to exit completely on window close.
                ExitAppOnClose = true;
            }
            // When MinimizeToTray is enabled, allow the window to ACTUALLY close & dispose
            // its WPF visual tree, D3D surface, and LiveCharts2 SkiaSharp memory;
            // App stays alive in the system tray and recreates MainWindow on demand!
        }

        base.OnClosing(e);
    }
}
