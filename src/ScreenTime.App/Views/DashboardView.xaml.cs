using System.Windows;
using System.Windows.Controls;

namespace ScreenTime.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    private void OnDashboardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        KpiGrid.Columns = e.NewSize.Width < 940 ? 3 : 5;
    }
}
