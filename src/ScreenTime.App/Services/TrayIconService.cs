using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using WinForms = System.Windows.Forms;

namespace ScreenTime.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ToolStripMenuItem _pauseResumeItem;
    private readonly Icon _trayIcon;
    private bool _disposed;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public event EventHandler? OpenRequested;
    public event EventHandler? PauseResumeRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _trayIcon = CreateAppIcon();

        var menu = new WinForms.ContextMenuStrip();
        var openItem = new WinForms.ToolStripMenuItem("Open ScreenTime");
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _pauseResumeItem = new WinForms.ToolStripMenuItem("Pause Tracking");
        _pauseResumeItem.Click += (_, _) => PauseResumeRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new WinForms.ToolStripMenuItem("Exit ScreenTime");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(openItem);
        menu.Items.Add(_pauseResumeItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "ScreenTime – Active",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateStatus(string tooltip, bool isPaused)
    {
        if (_disposed) return;
        var safeText = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        if (!string.Equals(_notifyIcon.Text, safeText, StringComparison.Ordinal))
        {
            _notifyIcon.Text = safeText;
        }
        var targetLabel = isPaused ? "Resume Tracking" : "Pause Tracking";
        if (!string.Equals(_pauseResumeItem.Text, targetLabel, StringComparison.Ordinal))
        {
            _pauseResumeItem.Text = targetLabel;
        }
    }

    public void ShowNotification(string title, string message, bool isWarning = false)
    {
        if (_disposed) return;
        _notifyIcon.ShowBalloonTip(
            4500,
            title,
            message,
            isWarning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new LinearGradientBrush(
                new Rectangle(0, 0, 32, 32),
                Color.FromArgb(99, 102, 241),
                Color.FromArgb(56, 189, 248),
                45f);
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(Color.White, 2.5f);
            g.DrawEllipse(ringPen, 7, 7, 18, 18);

            using var handPen = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(handPen, 16, 16, 16, 10);
            g.DrawLine(handPen, 16, 16, 21, 18);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
