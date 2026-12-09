using System.Globalization;
using ScreenTime.Core.Data;
using ScreenTime.Core.Models;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Services;

public enum AppSortBy
{
    DurationDescending = 0,
    DurationAscending = 1,
    NameAscending = 2,
    NameDescending = 3,
    SessionsDescending = 4
}

public sealed class AnalyticsService
{
    private readonly ScreenTimeRepository _repository;
    private readonly TimeZoneInfo _timeZone;

    public AnalyticsService(ScreenTimeRepository repository, TimeZoneInfo? timeZone = null)
    {
        _repository = repository;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    public DailyOverview GetDailyOverview(DateOnly date)
    {
        var records = _repository.GetActivityRecords(date, date);
        var activeRecords = records.Where(r => r.Kind == ActivityKind.Active).ToList();
        var idleRecords = records.Where(r => r.Kind == ActivityKind.Idle).ToList();

        var activeSeconds = activeRecords.Sum(r => r.DurationSeconds);
        var idleSeconds = idleRecords.Sum(r => r.DurationSeconds);

        DateTime? firstActivityLocal = activeRecords.Count > 0
            ? ToLocal(activeRecords.Min(r => r.StartUtc))
            : null;
        DateTime? lastActivityLocal = activeRecords.Count > 0
            ? ToLocal(activeRecords.Max(r => r.EndUtc))
            : null;

        var activeSessions = CountContinuousActiveSessions(records);
        var appSummaries = BuildAppSummaries(activeRecords, activeSeconds);
        var categoryBreakdown = BuildCategoryBreakdown(appSummaries, activeSeconds);
        var hourly = BuildHourlyDistribution(records);

        return new DailyOverview
        {
            Date = date,
            ActiveTime = TimeSpan.FromSeconds(activeSeconds),
            IdleTime = TimeSpan.FromSeconds(idleSeconds),
            FirstActivityLocal = firstActivityLocal,
            LastActivityLocal = lastActivityLocal,
            ActiveSessionCount = activeSessions,
            ApplicationsUsedCount = appSummaries.Count,
            MostUsedApplication = appSummaries.FirstOrDefault(),
            HourlyDistribution = hourly,
            TopApplications = appSummaries,
            CategoryBreakdown = categoryBreakdown
        };
    }

    public List<ApplicationUsageSummary> GetApplicationUsageRange(
        DateOnly startDate,
        DateOnly endDate,
        string? searchQuery = null,
        AppSortBy sortBy = AppSortBy.DurationDescending,
        string? categoryFilter = null)
    {
        var records = _repository.GetActivityRecords(startDate, endDate)
            .Where(r => r.Kind == ActivityKind.Active && r.ApplicationId.HasValue)
            .ToList();

        var totalActiveSeconds = records.Sum(r => r.DurationSeconds);
        var summaries = BuildAppSummaries(records, totalActiveSeconds);

        if (!string.IsNullOrWhiteSpace(categoryFilter) &&
            !string.Equals(categoryFilter, "All Categories", StringComparison.OrdinalIgnoreCase))
        {
            summaries = summaries
                .Where(a => string.Equals(a.Category, categoryFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var q = searchQuery.Trim();
            summaries = summaries
                .Where(a =>
                    a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.ExecutableName.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return sortBy switch
        {
            AppSortBy.DurationAscending => summaries.OrderBy(a => a.TotalDuration).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
            AppSortBy.NameAscending => summaries.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
            AppSortBy.NameDescending => summaries.OrderByDescending(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
            AppSortBy.SessionsDescending => summaries.OrderByDescending(a => a.SessionCount).ThenByDescending(a => a.TotalDuration).ToList(),
            _ => summaries.OrderByDescending(a => a.TotalDuration).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public ApplicationDetailReport GetApplicationDetail(long applicationId, DateOnly startDate, DateOnly endDate)
    {
        var allActiveInRange = _repository.GetActivityRecords(startDate, endDate)
            .Where(r => r.Kind == ActivityKind.Active)
            .ToList();
        var totalRangeActiveSeconds = allActiveInRange.Sum(r => r.DurationSeconds);

        var appRecords = allActiveInRange
            .Where(r => r.ApplicationId == applicationId)
            .ToList();

        var summary = BuildAppSummaries(appRecords, totalRangeActiveSeconds).FirstOrDefault()
                      ?? new ApplicationUsageSummary { ApplicationId = applicationId };

        var byDate = appRecords
            .GroupBy(r => r.LocalDate)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.DurationSeconds));

        var dailyHistory = new List<DailyTrendPoint>();
        var cursor = startDate;
        while (cursor <= endDate)
        {
            var key = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var secs = byDate.TryGetValue(key, out var v) ? v : 0;
            dailyHistory.Add(new DailyTrendPoint
            {
                Date = cursor,
                Label = cursor.ToString("MMM d", CultureInfo.InvariantCulture),
                ActiveTime = TimeSpan.FromSeconds(secs)
            });
            cursor = cursor.AddDays(1);
        }

        var dayCount = Math.Max(1, dailyHistory.Count);
        var avgSeconds = summary.TotalDuration.TotalSeconds / dayCount;

        return new ApplicationDetailReport
        {
            Summary = summary,
            DailyAverage = TimeSpan.FromSeconds(avgSeconds),
            DailyHistory = dailyHistory,
            RecentSessions = appRecords
                .OrderByDescending(r => r.StartUtc)
                .Take(50)
                .ToList()
        };
    }

    public List<DayComparisonItem> CompareDays(DateOnly dayA, DateOnly dayB)
    {
        var listA = GetApplicationUsageRange(dayA, dayA);
        var listB = GetApplicationUsageRange(dayB, dayB);

        var map = new Dictionary<long, DayComparisonItem>();
        foreach (var item in listA)
        {
            map[item.ApplicationId] = new DayComparisonItem
            {
                ApplicationId = item.ApplicationId,
                DisplayName = item.DisplayName,
                ExecutableName = item.ExecutableName,
                DayADuration = item.TotalDuration
            };
        }

        foreach (var item in listB)
        {
            if (map.TryGetValue(item.ApplicationId, out var existing))
            {
                existing.DayBDuration = item.TotalDuration;
            }
            else
            {
                map[item.ApplicationId] = new DayComparisonItem
                {
                    ApplicationId = item.ApplicationId,
                    DisplayName = item.DisplayName,
                    ExecutableName = item.ExecutableName,
                    DayBDuration = item.TotalDuration
                };
            }
        }

        return map.Values
            .OrderByDescending(x => x.DayADuration + x.DayBDuration)
            .ToList();
    }

    public List<DailyTrendPoint> GetDailyTrend(DateOnly endDate, int days)
    {
        var count = Math.Clamp(days, 1, 365);
        var startDate = endDate.AddDays(-(count - 1));
        var totalsByDate = _repository.GetDailyDurationTotals(startDate, endDate);

        var result = new List<DailyTrendPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var d = startDate.AddDays(i);
            var key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var totals = totalsByDate.GetValueOrDefault(key);
            result.Add(new DailyTrendPoint
            {
                Date = d,
                Label = count <= 7
                    ? d.ToString("ddd", CultureInfo.InvariantCulture)
                    : d.ToString("MMM d", CultureInfo.InvariantCulture),
                ActiveTime = TimeSpan.FromSeconds(totals.ActiveSeconds),
                IdleTime = TimeSpan.FromSeconds(totals.IdleSeconds)
            });
        }

        return result;
    }

    public WeeklyComparisonSummary GetWeeklyComparison(DateOnly referenceDate)
    {
        // Monday-anchored ISO week comparison: Current Week vs Previous Week.
        var offsetFromMonday = ((int)referenceDate.DayOfWeek + 6) % 7;
        var currentWeekStart = referenceDate.AddDays(-offsetFromMonday);
        var currentWeekEnd = currentWeekStart.AddDays(6);
        var previousWeekStart = currentWeekStart.AddDays(-7);

        var totalsByDate = _repository.GetDailyDurationTotals(previousWeekStart, currentWeekEnd);

        var days = new List<WeeklyComparisonPoint>(7);
        double currentTotal = 0;
        double prevTotal = 0;

        for (var i = 0; i < 7; i++)
        {
            var curDate = currentWeekStart.AddDays(i);
            var prevDate = previousWeekStart.AddDays(i);
            var curSecs = totalsByDate.GetValueOrDefault(curDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ActiveSeconds;
            var prevSecs = totalsByDate.GetValueOrDefault(prevDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ActiveSeconds;

            currentTotal += curSecs;
            prevTotal += prevSecs;

            days.Add(new WeeklyComparisonPoint
            {
                DayOfWeek = curDate.DayOfWeek,
                DayLabel = curDate.ToString("ddd", CultureInfo.InvariantCulture),
                CurrentWeekActive = TimeSpan.FromSeconds(curSecs),
                PreviousWeekActive = TimeSpan.FromSeconds(prevSecs)
            });
        }

        var pctChange = prevTotal > 1
            ? Math.Round((currentTotal - prevTotal) / prevTotal * 100.0, 1)
            : (currentTotal > 1 ? 100.0 : 0.0);

        return new WeeklyComparisonSummary
        {
            CurrentWeekTotal = TimeSpan.FromSeconds(currentTotal),
            PreviousWeekTotal = TimeSpan.FromSeconds(prevTotal),
            PercentChange = pctChange,
            Days = days
        };
    }

    private List<ApplicationUsageSummary> BuildAppSummaries(List<ActivityRecord> activeRecords, double totalActiveSeconds)
    {
        var groups = activeRecords
            .Where(r => r.ApplicationId.HasValue)
            .GroupBy(r => r.ApplicationId!.Value);

        var list = new List<ApplicationUsageSummary>();
        foreach (var g in groups)
        {
            var first = g.First();
            var durSeconds = g.Sum(r => r.DurationSeconds);
            var distinctSessions = g.Select(r => r.SessionGroupId).Distinct().Count();
            var activeDays = g.Select(r => r.LocalDate).Distinct().Count();

            list.Add(new ApplicationUsageSummary
            {
                ApplicationId = g.Key,
                ExecutableName = first.ExecutableName ?? "unknown.exe",
                DisplayName = first.DisplayName ?? first.ExecutableName ?? "Unknown",
                ExecutablePath = first.ExecutablePath,
                Category = AppCategories.Normalize(first.Category),
                CategorySource = CategorySources.Normalize(first.CategorySource),
                TotalDuration = TimeSpan.FromSeconds(durSeconds),
                SessionCount = distinctSessions,
                FirstUsedLocal = ToLocal(g.Min(r => r.StartUtc)),
                LastUsedLocal = ToLocal(g.Max(r => r.EndUtc)),
                PercentageOfActive = totalActiveSeconds > 0
                    ? Math.Round(durSeconds / totalActiveSeconds * 100.0, 1)
                    : 0,
                ActiveDaysCount = activeDays
            });
        }

        return list.OrderByDescending(a => a.TotalDuration).ToList();
    }

    private static List<CategoryUsageSummary> BuildCategoryBreakdown(
        List<ApplicationUsageSummary> appSummaries,
        double totalActiveSeconds)
    {
        return appSummaries
            .GroupBy(a => AppCategories.Normalize(a.Category), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var secs = g.Sum(a => a.TotalDuration.TotalSeconds);
                var cat = AppCategories.Normalize(g.Key);
                return new CategoryUsageSummary
                {
                    Category = cat,
                    ColorHex = AppCategories.GetColorHex(cat),
                    TotalDuration = TimeSpan.FromSeconds(secs),
                    PercentageOfActive = totalActiveSeconds > 0
                        ? Math.Round(secs / totalActiveSeconds * 100.0, 1)
                        : 0,
                    ApplicationCount = g.Count()
                };
            })
            .OrderByDescending(c => c.TotalDuration)
            .ToList();
    }

    private List<HourlyBucket> BuildHourlyDistribution(List<ActivityRecord> records)
    {
        var activeSecondsByHour = new double[24];
        var idleSecondsByHour = new double[24];

        foreach (var record in records)
        {
            var localStart = ToLocal(record.StartUtc);
            var localEnd = ToLocal(record.EndUtc);
            if (localEnd <= localStart)
            {
                continue;
            }

            var cursor = localStart;
            while (cursor < localEnd)
            {
                var hour = cursor.Hour;
                var nextHour = new DateTime(cursor.Year, cursor.Month, cursor.Day, hour, 0, 0, cursor.Kind).AddHours(1);
                var sliceEnd = nextHour < localEnd ? nextHour : localEnd;
                var secs = (sliceEnd - cursor).TotalSeconds;

                if (record.Kind == ActivityKind.Active)
                {
                    activeSecondsByHour[hour] += secs;
                }
                else
                {
                    idleSecondsByHour[hour] += secs;
                }

                cursor = sliceEnd;
            }
        }

        var buckets = new List<HourlyBucket>(24);
        for (var h = 0; h < 24; h++)
        {
            buckets.Add(new HourlyBucket
            {
                Hour = h,
                ActiveTime = TimeSpan.FromSeconds(activeSecondsByHour[h]),
                IdleTime = TimeSpan.FromSeconds(idleSecondsByHour[h])
            });
        }

        return buckets;
    }

    private static int CountContinuousActiveSessions(List<ActivityRecord> orderedRecords)
    {
        int count = 0;
        DateTime? lastActiveEnd = null;
        var gapThreshold = TimeSpan.FromMinutes(2);

        foreach (var rec in orderedRecords)
        {
            if (rec.Kind == ActivityKind.Idle)
            {
                // An idle block explicitly separates active sessions.
                lastActiveEnd = null;
                continue;
            }

            if (lastActiveEnd is null || (rec.StartUtc - lastActiveEnd.Value) > gapThreshold)
            {
                count++;
            }

            lastActiveEnd = rec.EndUtc;
        }

        return count;
    }

    private DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _timeZone);

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 1)
        {
            return "0m";
        }

        if (duration.TotalMinutes < 1)
        {
            return $"{(int)Math.Round(duration.TotalSeconds)}s";
        }

        var totalHours = (int)duration.TotalHours;
        var mins = duration.Minutes;

        if (totalHours > 0)
        {
            return mins > 0 ? $"{totalHours}h {mins}m" : $"{totalHours}h";
        }

        return $"{mins}m";
    }
}
