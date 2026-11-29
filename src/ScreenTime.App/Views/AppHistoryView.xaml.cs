using System.Windows.Controls;
using System.Windows.Input;
using ScreenTime.App.ViewModels;

namespace ScreenTime.App.Views;

public partial class AppHistoryView : UserControl
{
    public AppHistoryView()
    {
        InitializeComponent();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is AppHistoryViewModel vm && !string.IsNullOrEmpty(vm.SearchQuery))
        {
            vm.SearchQuery = string.Empty;
            e.Handled = true;
        }
    }
}
