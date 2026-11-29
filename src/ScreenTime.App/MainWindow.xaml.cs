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

    public bool AllowExit { get; set; }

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
        WindowChromeHelper.ApplyTitleBarTheme(this, ThemeManager.IsDark);
    }

    private void UpdateUiActivityState()
    {
        var active = IsVisible && WindowState != WindowState.Minimized;
        _viewModel.SetUiVisible(active);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowExit)
        {
            var settings = _repository.LoadSettings();
            if (settings.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            AllowExit = true;
            base.OnClosing(e);
            Application.Current.Shutdown(0);
            return;
        }

        base.OnClosing(e);
    }
}
