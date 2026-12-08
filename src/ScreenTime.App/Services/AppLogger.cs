using System.IO;
using System.Text;

namespace ScreenTime.App.Services;

/// <summary>
/// Lightweight, bounded local diagnostic logger writing to %LocalAppData%\ScreenTime\logs\screentime.log.
/// Rotates at 1 MB and never throws so background monitoring remains uninterrupted.
/// </summary>
public static class AppLogger
{
    private const long MaxLogBytes = 1024 * 1024;
    private static readonly object Sync = new();
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenTime",
        "logs");
    private static readonly string LogPath = Path.Combine(LogDir, "screentime.log");
    private static readonly string BackupLogPath = Path.Combine(LogDir, "screentime.log.1");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception ex)
    {
        var sb = new StringBuilder();
        sb.Append(context).Append(": ").Append(ex.GetType().Name).Append(" - ").AppendLine(ex.Message);
        if (!string.IsNullOrWhiteSpace(ex.StackTrace))
        {
            sb.AppendLine(ex.StackTrace);
        }
        Write("ERROR", sb.ToString().TrimEnd());
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDir);
                RotateIfNeeded();
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }

    private static void RotateIfNeeded()
    {
        if (!File.Exists(LogPath))
        {
            return;
        }

        var info = new FileInfo(LogPath);
        if (info.Length < MaxLogBytes)
        {
            return;
        }

        if (File.Exists(BackupLogPath))
        {
            File.Delete(BackupLogPath);
        }

        File.Move(LogPath, BackupLogPath);
    }
}
