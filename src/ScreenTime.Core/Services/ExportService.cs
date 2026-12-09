using System.Globalization;
using System.Text;
using ScreenTime.Core.Data;

namespace ScreenTime.Core.Services;

public sealed class ExportService
{
    private readonly ScreenTimeRepository _repository;
    private readonly AnalyticsService _analytics;

    public ExportService(ScreenTimeRepository repository, AnalyticsService analytics)
    {
        _repository = repository;
        _analytics = analytics;
    }

    public void ExportApplicationSummaryCsv(string filePath, DateOnly startDate, DateOnly endDate)
    {
        var items = _analytics.GetApplicationUsageRange(startDate, endDate);
        var sb = new StringBuilder();
        sb.AppendLine("Application,Executable,Category,TotalSeconds,FormattedDuration,Sessions,ActiveDays,PercentOfActive,FirstUsedLocal,LastUsedLocal");

        foreach (var item in items)
        {
            sb.AppendLine(string.Join(",",
                CsvEscape(item.DisplayName),
                CsvEscape(item.ExecutableName),
                CsvEscape(item.Category),
                Math.Round(item.TotalDuration.TotalSeconds, 1).ToString(CultureInfo.InvariantCulture),
                CsvEscape(AnalyticsService.FormatDuration(item.TotalDuration)),
                item.SessionCount.ToString(CultureInfo.InvariantCulture),
                item.ActiveDaysCount.ToString(CultureInfo.InvariantCulture),
                item.PercentageOfActive.ToString("0.0", CultureInfo.InvariantCulture),
                CsvEscape(item.FirstUsedLocal?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? ""),
                CsvEscape(item.LastUsedLocal?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "")));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public void ExportRawActivityCsv(string filePath, DateOnly startDate, DateOnly endDate)
    {
        var records = _repository.GetActivityRecords(startDate, endDate);
        var sb = new StringBuilder();
        sb.AppendLine("LocalDate,Kind,Application,Executable,Category,StartUtc,EndUtc,DurationSeconds,SessionGroupId");

        foreach (var r in records)
        {
            sb.AppendLine(string.Join(",",
                CsvEscape(r.LocalDate),
                r.Kind.ToString(),
                CsvEscape(r.DisplayName ?? ""),
                CsvEscape(r.ExecutableName ?? ""),
                CsvEscape(r.Category ?? ""),
                CsvEscape(ScreenTimeRepository.ToIso(r.StartUtc)),
                CsvEscape(ScreenTimeRepository.ToIso(r.EndUtc)),
                Math.Round(r.DurationSeconds, 2).ToString(CultureInfo.InvariantCulture),
                CsvEscape(r.SessionGroupId)));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string CsvEscape(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Neutralize spreadsheet formula injection (CWE-1236) for values derived from app names/titles.
        var first = value[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
