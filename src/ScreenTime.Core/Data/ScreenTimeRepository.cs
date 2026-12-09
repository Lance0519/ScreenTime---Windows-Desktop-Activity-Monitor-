using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ScreenTime.Core.Models;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Data;

public sealed class ScreenTimeRepository
{
    private readonly ScreenTimeDatabase _database;
    private readonly object _writeLock = new();
    private readonly TimeZoneInfo _timeZone;
    private AppSettings? _cachedSettings;

    public ScreenTimeRepository(ScreenTimeDatabase database, TimeZoneInfo? timeZone = null)
    {
        _database = database;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
    }

    public string DatabasePath => _database.DatabasePath;

    public ApplicationInfo UpsertApplication(string executableName, string displayName, string? executablePath, DateTime seenUtc)
    {
        var normalizedExe = NormalizeExecutable(executableName);
        var cleanDisplay = string.IsNullOrWhiteSpace(displayName) ? normalizedExe : displayName.Trim();
        var seenIso = ToIso(seenUtc);

        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            using (var check = conn.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = """
                    SELECT Id, ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource
                    FROM Applications
                    WHERE ExecutableName = $exe;
                    """;
                check.Parameters.AddWithValue("$exe", normalizedExe);

                using var reader = check.ExecuteReader();
                if (reader.Read())
                {
                    var existing = ReadApplication(reader);
                    reader.Close();

                    var updatedDisplay = ShouldUpdateDisplayName(existing.DisplayName, cleanDisplay, normalizedExe)
                        ? cleanDisplay
                        : existing.DisplayName;
                    var updatedPath = !string.IsNullOrWhiteSpace(executablePath)
                        ? executablePath
                        : existing.ExecutablePath;
                    var updatedFirst = seenUtc < existing.FirstSeenUtc ? seenUtc : existing.FirstSeenUtc;
                    var updatedLast = seenUtc > existing.LastSeenUtc ? seenUtc : existing.LastSeenUtc;

                    var updatedCategory = existing.Category;
                    var updatedSource = existing.CategorySource;
                    if (!string.Equals(existing.CategorySource, CategorySources.Manual, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(existing.Category, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
                    {
                        var reInferred = ApplicationCategoryResolver.InferCategory(normalizedExe, updatedDisplay, updatedPath);
                        if (!string.Equals(reInferred, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
                        {
                            updatedCategory = reInferred;
                            updatedSource = CategorySources.Auto;
                        }
                    }

                    using var update = conn.CreateCommand();
                    update.Transaction = tx;
                    update.CommandText = """
                        UPDATE Applications
                        SET DisplayName = $display,
                            ExecutablePath = $path,
                            FirstSeenUtc = $first,
                            LastSeenUtc = $last,
                            Category = $cat,
                            CategorySource = $src
                        WHERE Id = $id;
                        """;
                    update.Parameters.AddWithValue("$display", updatedDisplay);
                    update.Parameters.AddWithValue("$path", (object?)updatedPath ?? DBNull.Value);
                    update.Parameters.AddWithValue("$first", ToIso(updatedFirst));
                    update.Parameters.AddWithValue("$last", ToIso(updatedLast));
                    update.Parameters.AddWithValue("$cat", updatedCategory);
                    update.Parameters.AddWithValue("$src", updatedSource);
                    update.Parameters.AddWithValue("$id", existing.Id);
                    update.ExecuteNonQuery();

                    tx.Commit();
                    existing.DisplayName = updatedDisplay;
                    existing.ExecutablePath = updatedPath;
                    existing.FirstSeenUtc = updatedFirst;
                    existing.LastSeenUtc = updatedLast;
                    existing.Category = updatedCategory;
                    existing.CategorySource = updatedSource;
                    return existing;
                }
            }

            var inferredCategory = ApplicationCategoryResolver.InferCategory(normalizedExe, cleanDisplay, executablePath);
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO Applications (ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource)
                VALUES ($exe, $display, $path, $first, $last, 0, $cat, $src);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$exe", normalizedExe);
            insert.Parameters.AddWithValue("$display", cleanDisplay);
            insert.Parameters.AddWithValue("$path", (object?)executablePath ?? DBNull.Value);
            insert.Parameters.AddWithValue("$first", seenIso);
            insert.Parameters.AddWithValue("$last", seenIso);
            insert.Parameters.AddWithValue("$cat", inferredCategory);
            insert.Parameters.AddWithValue("$src", CategorySources.Auto);

            var id = (long)(insert.ExecuteScalar() ?? 0L);
            tx.Commit();

            return new ApplicationInfo
            {
                Id = id,
                ExecutableName = normalizedExe,
                DisplayName = cleanDisplay,
                ExecutablePath = executablePath,
                FirstSeenUtc = seenUtc,
                LastSeenUtc = seenUtc,
                IsExcluded = false,
                Category = inferredCategory,
                CategorySource = CategorySources.Auto
            };
        }
    }

    public List<ApplicationInfo> GetAllApplications(bool includeExcluded = false)
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = includeExcluded
            ? "SELECT Id, ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource FROM Applications ORDER BY DisplayName COLLATE NOCASE;"
            : "SELECT Id, ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource FROM Applications WHERE IsExcluded = 0 ORDER BY DisplayName COLLATE NOCASE;";

        var list = new List<ApplicationInfo>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadApplication(reader));
        }
        return list;
    }

    public ApplicationInfo? GetApplicationById(long applicationId)
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource
            FROM Applications
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", applicationId);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadApplication(reader) : null;
    }

    public void SetApplicationExcluded(long applicationId, bool excluded)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Applications SET IsExcluded = $ex WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$ex", excluded ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", applicationId);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetApplicationCategory(long applicationId, string category, string source = CategorySources.Manual)
    {
        var normalized = AppCategories.Normalize(category);
        var normalizedSource = CategorySources.Normalize(source);
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Applications SET Category = $cat, CategorySource = $src WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$cat", normalized);
            cmd.Parameters.AddWithValue("$src", normalizedSource);
            cmd.Parameters.AddWithValue("$id", applicationId);
            cmd.ExecuteNonQuery();
        }
    }

    public string ResetApplicationCategoryToAuto(long applicationId)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            string exe;
            string display;
            string? path;
            using (var sel = conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT ExecutableName, DisplayName, ExecutablePath FROM Applications WHERE Id = $id;";
                sel.Parameters.AddWithValue("$id", applicationId);
                using var r = sel.ExecuteReader();
                if (!r.Read())
                {
                    return AppCategories.Other;
                }
                exe = r.GetString(0);
                display = r.GetString(1);
                path = r.IsDBNull(2) ? null : r.GetString(2);
            }

            var inferred = ApplicationCategoryResolver.InferCategory(exe, display, path);
            using (var upd = conn.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = "UPDATE Applications SET Category = $cat, CategorySource = 'Auto' WHERE Id = $id;";
                upd.Parameters.AddWithValue("$cat", inferred);
                upd.Parameters.AddWithValue("$id", applicationId);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
            return inferred;
        }
    }

    public int ReapplyLocalCategories()
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            var candidates = new List<(long Id, string Exe, string Display, string? Path)>();
            using (var sel = conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = """
                    SELECT Id, ExecutableName, DisplayName, ExecutablePath
                    FROM Applications
                    WHERE IsExcluded = 0
                      AND COALESCE(CategorySource, 'Auto') != 'Manual'
                      AND (Category IS NULL OR Category = '' OR Category = 'Other');
                    """;
                using var r = sel.ExecuteReader();
                while (r.Read())
                {
                    candidates.Add((
                        r.GetInt64(0),
                        r.GetString(1),
                        r.GetString(2),
                        r.IsDBNull(3) ? null : r.GetString(3)));
                }
            }

            int updated = 0;
            foreach (var (id, exe, display, path) in candidates)
            {
                var inferred = ApplicationCategoryResolver.InferCategory(exe, display, path);
                if (!string.Equals(inferred, AppCategories.Other, StringComparison.OrdinalIgnoreCase))
                {
                    using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE Applications SET Category = $cat, CategorySource = 'Auto' WHERE Id = $id;";
                    upd.Parameters.AddWithValue("$cat", inferred);
                    upd.Parameters.AddWithValue("$id", id);
                    upd.ExecuteNonQuery();
                    updated++;
                }
            }

            tx.Commit();
            return updated;
        }
    }

    public List<ApplicationInfo> GetUncategorizedApplications()
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ExecutableName, DisplayName, ExecutablePath, FirstSeenUtc, LastSeenUtc, IsExcluded, Category, CategorySource
            FROM Applications
            WHERE IsExcluded = 0
              AND COALESCE(CategorySource, 'Auto') != 'Manual'
              AND (Category IS NULL OR Category = '' OR Category = 'Other')
            ORDER BY LastSeenUtc DESC;
            """;

        var list = new List<ApplicationInfo>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadApplication(reader));
        }
        return list;
    }

    public CategoryLookupCacheEntry? GetCategoryLookupCache(string executableName)
    {
        var norm = NormalizeExecutable(executableName);
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ExecutableName, QueryTerm, ResolvedCategory, Provider, Description, CheckedUtc
            FROM CategoryLookupCache
            WHERE ExecutableName = $exe;
            """;
        cmd.Parameters.AddWithValue("$exe", norm);

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new CategoryLookupCacheEntry
        {
            ExecutableName = reader.GetString(0),
            QueryTerm = reader.GetString(1),
            ResolvedCategory = reader.IsDBNull(2) ? null : reader.GetString(2),
            Provider = reader.IsDBNull(3) ? null : reader.GetString(3),
            Description = reader.IsDBNull(4) ? null : reader.GetString(4),
            CheckedUtc = FromIso(reader.GetString(5))
        };
    }

    public void SaveCategoryLookupCache(CategoryLookupCacheEntry entry)
    {
        var norm = NormalizeExecutable(entry.ExecutableName);
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO CategoryLookupCache (ExecutableName, QueryTerm, ResolvedCategory, Provider, Description, CheckedUtc)
                VALUES ($exe, $term, $cat, $prov, $desc, $checked)
                ON CONFLICT(ExecutableName) DO UPDATE SET
                    QueryTerm = excluded.QueryTerm,
                    ResolvedCategory = excluded.ResolvedCategory,
                    Provider = excluded.Provider,
                    Description = excluded.Description,
                    CheckedUtc = excluded.CheckedUtc;
                """;
            cmd.Parameters.AddWithValue("$exe", norm);
            cmd.Parameters.AddWithValue("$term", entry.QueryTerm);
            cmd.Parameters.AddWithValue("$cat", (object?)entry.ResolvedCategory ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prov", (object?)entry.Provider ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$desc", (object?)entry.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$checked", ToIso(entry.CheckedUtc));
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearCategoryLookupCache(string? executableName = null)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            if (string.IsNullOrWhiteSpace(executableName))
            {
                cmd.CommandText = "DELETE FROM CategoryLookupCache;";
            }
            else
            {
                cmd.CommandText = "DELETE FROM CategoryLookupCache WHERE ExecutableName = $exe;";
                cmd.Parameters.AddWithValue("$exe", NormalizeExecutable(executableName));
            }
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Inserts one or more non-overlapping activity records, splitting cleanly across local midnight boundaries.
    /// Returns the ID of the last inserted segment (or 0 if fully overlapped/empty).
    /// </summary>
    public long RecordActivityInterval(
        ActivityKind kind,
        long? applicationId,
        DateTime startUtc,
        DateTime endUtc,
        string sessionGroupId,
        bool isContinuation = false)
    {
        if (endUtc <= startUtc)
        {
            return 0;
        }

        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            // Prevent overlapping or duplicate records against already committed history.
            var lastEndUtc = GetLatestRecordEndUtcInternal(conn, tx);
            if (lastEndUtc.HasValue && startUtc < lastEndUtc.Value)
            {
                startUtc = lastEndUtc.Value;
            }

            if (endUtc <= startUtc || (endUtc - startUtc).TotalSeconds < 0.15)
            {
                return 0;
            }

            long lastId = 0;
            var slices = SplitByLocalMidnight(startUtc, endUtc, _timeZone);
            for (var i = 0; i < slices.Count; i++)
            {
                var (sliceStart, sliceEnd, localDate) = slices[i];
                var duration = (sliceEnd - sliceStart).TotalSeconds;
                if (duration < 0.15)
                {
                    continue;
                }

                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO ActivityRecords (Kind, ApplicationId, StartUtc, EndUtc, DurationSeconds, LocalDate, SessionGroupId, IsContinuation)
                    VALUES ($kind, $appId, $start, $end, $dur, $date, $groupId, $cont);
                    SELECT last_insert_rowid();
                    """;
                insert.Parameters.AddWithValue("$kind", (int)kind);
                insert.Parameters.AddWithValue("$appId", (object?)applicationId ?? DBNull.Value);
                insert.Parameters.AddWithValue("$start", ToIso(sliceStart));
                insert.Parameters.AddWithValue("$end", ToIso(sliceEnd));
                insert.Parameters.AddWithValue("$dur", duration);
                insert.Parameters.AddWithValue("$date", localDate);
                insert.Parameters.AddWithValue("$groupId", sessionGroupId);
                insert.Parameters.AddWithValue("$cont", (isContinuation || i > 0) ? 1 : 0);

                lastId = (long)(insert.ExecuteScalar() ?? 0L);
            }

            tx.Commit();
            return lastId;
        }
    }

    /// <summary>
    /// Extends an existing in-progress activity record cleanly, automatically splitting if it crosses local midnight.
    /// Returns the ID of the active tail record.
    /// </summary>
    public long ExtendActivityRecord(long recordId, DateTime newEndUtc)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            ActivityRecord? current = null;
            using (var get = conn.CreateCommand())
            {
                get.Transaction = tx;
                get.CommandText = """
                    SELECT Id, Kind, ApplicationId, StartUtc, EndUtc, DurationSeconds, LocalDate, SessionGroupId, IsContinuation
                    FROM ActivityRecords
                    WHERE Id = $id;
                    """;
                get.Parameters.AddWithValue("$id", recordId);
                using var reader = get.ExecuteReader();
                if (reader.Read())
                {
                    current = new ActivityRecord
                    {
                        Id = reader.GetInt64(0),
                        Kind = (ActivityKind)reader.GetInt32(1),
                        ApplicationId = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                        StartUtc = FromIso(reader.GetString(3)),
                        EndUtc = FromIso(reader.GetString(4)),
                        DurationSeconds = reader.GetDouble(5),
                        LocalDate = reader.GetString(6),
                        SessionGroupId = reader.GetString(7),
                        IsContinuation = reader.GetInt32(8) == 1
                    };
                }
            }

            if (current is null || newEndUtc <= current.EndUtc)
            {
                return recordId;
            }

            var slices = SplitByLocalMidnight(current.StartUtc, newEndUtc, _timeZone);
            if (slices.Count == 0)
            {
                return recordId;
            }

            // Update the first slice on the existing row.
            var first = slices[0];
            var firstDuration = (first.EndUtc - first.StartUtc).TotalSeconds;
            using (var update = conn.CreateCommand())
            {
                update.Transaction = tx;
                update.CommandText = """
                    UPDATE ActivityRecords
                    SET EndUtc = $end, DurationSeconds = $dur
                    WHERE Id = $id;
                    """;
                update.Parameters.AddWithValue("$end", ToIso(first.EndUtc));
                update.Parameters.AddWithValue("$dur", firstDuration);
                update.Parameters.AddWithValue("$id", recordId);
                update.ExecuteNonQuery();
            }

            var tailId = recordId;
            for (var i = 1; i < slices.Count; i++)
            {
                var slice = slices[i];
                var dur = (slice.EndUtc - slice.StartUtc).TotalSeconds;
                if (dur < 0.25)
                {
                    continue;
                }

                using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO ActivityRecords (Kind, ApplicationId, StartUtc, EndUtc, DurationSeconds, LocalDate, SessionGroupId, IsContinuation)
                    VALUES ($kind, $appId, $start, $end, $dur, $date, $groupId, 1);
                    SELECT last_insert_rowid();
                    """;
                insert.Parameters.AddWithValue("$kind", (int)current.Kind);
                insert.Parameters.AddWithValue("$appId", (object?)current.ApplicationId ?? DBNull.Value);
                insert.Parameters.AddWithValue("$start", ToIso(slice.StartUtc));
                insert.Parameters.AddWithValue("$end", ToIso(slice.EndUtc));
                insert.Parameters.AddWithValue("$dur", dur);
                insert.Parameters.AddWithValue("$date", slice.LocalDate);
                insert.Parameters.AddWithValue("$groupId", current.SessionGroupId);
                tailId = (long)(insert.ExecuteScalar() ?? tailId);
            }

            tx.Commit();
            return tailId;
        }
    }

    /// <summary>
    /// Trims the tail of an active record when back-dating an idle transition so idle time is not double-counted as active.
    /// </summary>
    public void TrimActiveRecordEnd(long recordId, DateTime trimmedEndUtc)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            DateTime startUtc;
            DateTime endUtc;
            using (var get = conn.CreateCommand())
            {
                get.Transaction = tx;
                get.CommandText = "SELECT StartUtc, EndUtc FROM ActivityRecords WHERE Id = $id;";
                get.Parameters.AddWithValue("$id", recordId);
                using var reader = get.ExecuteReader();
                if (!reader.Read())
                {
                    return;
                }
                startUtc = FromIso(reader.GetString(0));
                endUtc = FromIso(reader.GetString(1));
            }

            if (trimmedEndUtc >= endUtc)
            {
                return;
            }

            if (trimmedEndUtc <= startUtc || (trimmedEndUtc - startUtc).TotalSeconds < 0.5)
            {
                using var del = conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM ActivityRecords WHERE Id = $id;";
                del.Parameters.AddWithValue("$id", recordId);
                del.ExecuteNonQuery();
            }
            else
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE ActivityRecords
                    SET EndUtc = $end, DurationSeconds = $dur
                    WHERE Id = $id;
                    """;
                upd.Parameters.AddWithValue("$end", ToIso(trimmedEndUtc));
                upd.Parameters.AddWithValue("$dur", (trimmedEndUtc - startUtc).TotalSeconds);
                upd.Parameters.AddWithValue("$id", recordId);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    /// <summary>
    /// Removes any active slices from a session group that fall strictly after a back-dated idle start timestamp
    /// (for example if an active session crossed midnight while the user was becoming idle).
    /// </summary>
    public void TrimRecordsAfter(string sessionGroupId, DateTime cutoffUtc)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            var rows = new List<(long Id, DateTime StartUtc, DateTime EndUtc)>();
            using (var sel = conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = """
                    SELECT Id, StartUtc, EndUtc
                    FROM ActivityRecords
                    WHERE SessionGroupId = $gid AND Kind = 0 AND EndUtc > $cutoff
                    ORDER BY StartUtc;
                    """;
                sel.Parameters.AddWithValue("$gid", sessionGroupId);
                sel.Parameters.AddWithValue("$cutoff", ToIso(cutoffUtc));
                using var r = sel.ExecuteReader();
                while (r.Read())
                {
                    rows.Add((r.GetInt64(0), FromIso(r.GetString(1)), FromIso(r.GetString(2))));
                }
            }

            foreach (var row in rows)
            {
                if (cutoffUtc <= row.StartUtc || (cutoffUtc - row.StartUtc).TotalSeconds < 0.5)
                {
                    using var del = conn.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM ActivityRecords WHERE Id = $id;";
                    del.Parameters.AddWithValue("$id", row.Id);
                    del.ExecuteNonQuery();
                }
                else
                {
                    using var upd = conn.CreateCommand();
                    upd.Transaction = tx;
                    upd.CommandText = "UPDATE ActivityRecords SET EndUtc = $end, DurationSeconds = $dur WHERE Id = $id;";
                    upd.Parameters.AddWithValue("$end", ToIso(cutoffUtc));
                    upd.Parameters.AddWithValue("$dur", (cutoffUtc - row.StartUtc).TotalSeconds);
                    upd.Parameters.AddWithValue("$id", row.Id);
                    upd.ExecuteNonQuery();
                }
            }

            tx.Commit();
        }
    }

    public List<ActivityRecord> GetActivityRecords(DateOnly startDate, DateOnly endDate, long? applicationId = null)
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();

        var sql = """
            SELECT r.Id, r.Kind, r.ApplicationId, a.ExecutableName, a.DisplayName, a.ExecutablePath,
                   r.StartUtc, r.EndUtc, r.DurationSeconds, r.LocalDate, r.SessionGroupId, r.IsContinuation,
                   COALESCE(a.Category, 'Other'), COALESCE(a.CategorySource, 'Auto')
            FROM ActivityRecords r
            LEFT JOIN Applications a ON r.ApplicationId = a.Id
            WHERE r.LocalDate >= $start AND r.LocalDate <= $end
              AND (r.ApplicationId IS NULL OR COALESCE(a.IsExcluded, 0) = 0)
            """;

        if (applicationId.HasValue)
        {
            sql += " AND r.ApplicationId = $appId";
        }

        sql += " ORDER BY r.StartUtc ASC;";
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$start", startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (applicationId.HasValue)
        {
            cmd.Parameters.AddWithValue("$appId", applicationId.Value);
        }

        var list = new List<ActivityRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ActivityRecord
            {
                Id = reader.GetInt64(0),
                Kind = (ActivityKind)reader.GetInt32(1),
                ApplicationId = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                ExecutableName = reader.IsDBNull(3) ? null : reader.GetString(3),
                DisplayName = reader.IsDBNull(4) ? null : reader.GetString(4),
                ExecutablePath = reader.IsDBNull(5) ? null : reader.GetString(5),
                StartUtc = FromIso(reader.GetString(6)),
                EndUtc = FromIso(reader.GetString(7)),
                DurationSeconds = reader.GetDouble(8),
                LocalDate = reader.GetString(9),
                SessionGroupId = reader.GetString(10),
                IsContinuation = reader.GetInt32(11) == 1,
                Category = reader.IsDBNull(12) ? AppCategories.Other : reader.GetString(12),
                CategorySource = reader.IsDBNull(13) ? CategorySources.Auto : CategorySources.Normalize(reader.GetString(13))
            });
        }

        return list;
    }

    /// <summary>
    /// Aggregates active and idle durations per local date directly in SQL to avoid loading raw records
    /// for multi-day trend and weekly comparison queries.
    /// </summary>
    public Dictionary<string, (double ActiveSeconds, double IdleSeconds)> GetDailyDurationTotals(
        DateOnly startDate,
        DateOnly endDate)
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.LocalDate,
                   SUM(CASE WHEN r.Kind = 0 THEN r.DurationSeconds ELSE 0 END) AS ActiveSeconds,
                   SUM(CASE WHEN r.Kind = 1 THEN r.DurationSeconds ELSE 0 END) AS IdleSeconds
            FROM ActivityRecords r
            LEFT JOIN Applications a ON r.ApplicationId = a.Id
            WHERE r.LocalDate >= $start AND r.LocalDate <= $end
              AND (r.ApplicationId IS NULL OR COALESCE(a.IsExcluded, 0) = 0)
            GROUP BY r.LocalDate;
            """;
        cmd.Parameters.AddWithValue("$start", startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        var result = new Dictionary<string, (double ActiveSeconds, double IdleSeconds)>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var dateKey = reader.GetString(0);
            var active = reader.IsDBNull(1) ? 0.0 : reader.GetDouble(1);
            var idle = reader.IsDBNull(2) ? 0.0 : reader.GetDouble(2);
            result[dateKey] = (active, idle);
        }

        return result;
    }

    public HashSet<string> LoadNotifiedGoalKeysForDate(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Settings WHERE Key = 'GoalAlertState';";
        var raw = cmd.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        try
        {
            var state = JsonSerializer.Deserialize<GoalAlertStateRecord>(raw);
            if (state is not null && string.Equals(state.Date, dateKey, StringComparison.Ordinal) && state.Keys is not null)
            {
                return new HashSet<string>(state.Keys, StringComparer.Ordinal);
            }
        }
        catch
        {
            // Ignore malformed state and start fresh for the day.
        }

        return new HashSet<string>(StringComparer.Ordinal);
    }

    public void SaveNotifiedGoalKeysForDate(DateOnly date, IEnumerable<string> keys)
    {
        var payload = JsonSerializer.Serialize(new GoalAlertStateRecord(
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            keys.Distinct(StringComparer.Ordinal).ToList()));

        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Settings (Key, Value) VALUES ('GoalAlertState', $v)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                """;
            cmd.Parameters.AddWithValue("$v", payload);
            cmd.ExecuteNonQuery();
        }
    }

    private sealed record GoalAlertStateRecord(string Date, List<string> Keys);

    public long StartSystemSession(SystemSessionKind kind, string startReason, DateTime startUtc)
    {
        var localDate = ToLocalDate(startUtc, _timeZone);
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO SystemSessions (Kind, StartReason, StartUtc, LocalDate)
                VALUES ($kind, $reason, $start, $date);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$kind", (int)kind);
            cmd.Parameters.AddWithValue("$reason", startReason);
            cmd.Parameters.AddWithValue("$start", ToIso(startUtc));
            cmd.Parameters.AddWithValue("$date", localDate);
            return (long)(cmd.ExecuteScalar() ?? 0L);
        }
    }

    public void EndSystemSession(long sessionId, string endReason, DateTime endUtc)
    {
        if (sessionId <= 0)
        {
            return;
        }

        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE SystemSessions
                SET EndReason = $reason, EndUtc = $end
                WHERE Id = $id AND EndUtc IS NULL;
                """;
            cmd.Parameters.AddWithValue("$reason", endReason);
            cmd.Parameters.AddWithValue("$end", ToIso(endUtc));
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    public void CloseOrphanedSystemSessions(DateTime fallbackUtc)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            var lastActivityUtc = GetLatestRecordEndUtcInternal(conn, tx);
            var openIds = new List<(long Id, DateTime StartUtc)>();

            using (var sel = conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT Id, StartUtc FROM SystemSessions WHERE EndUtc IS NULL;";
                using var r = sel.ExecuteReader();
                while (r.Read())
                {
                    openIds.Add((r.GetInt64(0), FromIso(r.GetString(1))));
                }
            }

            foreach (var (id, startUtc) in openIds)
            {
                var closeUtc = lastActivityUtc.HasValue && lastActivityUtc.Value >= startUtc
                    ? lastActivityUtc.Value
                    : (fallbackUtc >= startUtc ? fallbackUtc : startUtc);

                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE SystemSessions
                    SET EndReason = 'UnexpectedShutdown', EndUtc = $end
                    WHERE Id = $id;
                    """;
                upd.Parameters.AddWithValue("$end", ToIso(closeUtc));
                upd.Parameters.AddWithValue("$id", id);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public List<SystemSessionRecord> GetSystemSessions(DateOnly startDate, DateOnly endDate)
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Kind, StartReason, EndReason, StartUtc, EndUtc, LocalDate
            FROM SystemSessions
            WHERE LocalDate >= $start AND LocalDate <= $end
            ORDER BY StartUtc DESC;
            """;
        cmd.Parameters.AddWithValue("$start", startDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        var list = new List<SystemSessionRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new SystemSessionRecord
            {
                Id = reader.GetInt64(0),
                Kind = (SystemSessionKind)reader.GetInt32(1),
                StartReason = reader.GetString(2),
                EndReason = reader.IsDBNull(3) ? null : reader.GetString(3),
                StartUtc = FromIso(reader.GetString(4)),
                EndUtc = reader.IsDBNull(5) ? null : FromIso(reader.GetString(5)),
                LocalDate = reader.GetString(6)
            });
        }
        return list;
    }

    public List<ScreenTimeGoal> GetGoals()
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT g.Id, g.GoalType, g.ApplicationId, a.ExecutableName, a.DisplayName,
                   g.DailyLimitMinutes, g.IsEnabled, g.NotifyOnWarning, g.NotifyOnExceeded, g.UpdatedUtc
            FROM Goals g
            LEFT JOIN Applications a ON g.ApplicationId = a.Id
            ORDER BY g.GoalType ASC, COALESCE(a.DisplayName, '') COLLATE NOCASE ASC;
            """;

        var list = new List<ScreenTimeGoal>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ScreenTimeGoal
            {
                Id = reader.GetInt64(0),
                GoalType = (GoalType)reader.GetInt32(1),
                ApplicationId = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                ExecutableName = reader.IsDBNull(3) ? null : reader.GetString(3),
                ApplicationDisplayName = reader.IsDBNull(4) ? null : reader.GetString(4),
                DailyLimitMinutes = reader.GetInt32(5),
                IsEnabled = reader.GetInt32(6) == 1,
                NotifyOnWarning = reader.GetInt32(7) == 1,
                NotifyOnExceeded = reader.GetInt32(8) == 1,
                UpdatedUtc = FromIso(reader.GetString(9))
            });
        }
        return list;
    }

    public long UpsertGoal(ScreenTimeGoal goal)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();
            var nowIso = ToIso(DateTime.UtcNow);

            long? existingId = null;
            using (var check = conn.CreateCommand())
            {
                check.Transaction = tx;
                if (goal.GoalType == GoalType.DailyTotal)
                {
                    check.CommandText = "SELECT Id FROM Goals WHERE GoalType = 0 AND ApplicationId IS NULL;";
                }
                else
                {
                    check.CommandText = "SELECT Id FROM Goals WHERE GoalType = 1 AND ApplicationId = $appId;";
                    check.Parameters.AddWithValue("$appId", (object?)goal.ApplicationId ?? DBNull.Value);
                }

                var res = check.ExecuteScalar();
                if (res is long id)
                {
                    existingId = id;
                }
            }

            if (existingId.HasValue)
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE Goals
                    SET DailyLimitMinutes = $mins,
                        IsEnabled = $en,
                        NotifyOnWarning = $warn,
                        NotifyOnExceeded = $exc,
                        UpdatedUtc = $upd
                    WHERE Id = $id;
                    """;
                upd.Parameters.AddWithValue("$mins", goal.DailyLimitMinutes);
                upd.Parameters.AddWithValue("$en", goal.IsEnabled ? 1 : 0);
                upd.Parameters.AddWithValue("$warn", goal.NotifyOnWarning ? 1 : 0);
                upd.Parameters.AddWithValue("$exc", goal.NotifyOnExceeded ? 1 : 0);
                upd.Parameters.AddWithValue("$upd", nowIso);
                upd.Parameters.AddWithValue("$id", existingId.Value);
                upd.ExecuteNonQuery();
                tx.Commit();
                return existingId.Value;
            }

            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO Goals (GoalType, ApplicationId, DailyLimitMinutes, IsEnabled, NotifyOnWarning, NotifyOnExceeded, UpdatedUtc)
                VALUES ($type, $appId, $mins, $en, $warn, $exc, $upd);
                SELECT last_insert_rowid();
                """;
            ins.Parameters.AddWithValue("$type", (int)goal.GoalType);
            ins.Parameters.AddWithValue("$appId", goal.GoalType == GoalType.DailyTotal ? DBNull.Value : (object?)goal.ApplicationId ?? DBNull.Value);
            ins.Parameters.AddWithValue("$mins", goal.DailyLimitMinutes);
            ins.Parameters.AddWithValue("$en", goal.IsEnabled ? 1 : 0);
            ins.Parameters.AddWithValue("$warn", goal.NotifyOnWarning ? 1 : 0);
            ins.Parameters.AddWithValue("$exc", goal.NotifyOnExceeded ? 1 : 0);
            ins.Parameters.AddWithValue("$upd", nowIso);
            var newId = (long)(ins.ExecuteScalar() ?? 0L);
            tx.Commit();
            return newId;
        }
    }

    public void DeleteGoal(long goalId)
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Goals WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", goalId);
            cmd.ExecuteNonQuery();
        }
    }

    public AppSettings LoadSettings()
    {
        lock (_writeLock)
        {
            if (_cachedSettings is not null)
            {
                return CloneSettings(_cachedSettings);
            }
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var conn = _database.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Key, Value FROM Settings;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                map[r.GetString(0)] = r.GetString(1);
            }
        }

        var settings = new AppSettings();
        if (map.TryGetValue(nameof(AppSettings.IdleThresholdSeconds), out var idleStr) && int.TryParse(idleStr, out var idle))
            settings.IdleThresholdSeconds = Math.Clamp(idle, 30, 3600);
        if (map.TryGetValue(nameof(AppSettings.PollingIntervalMs), out var pollStr) && int.TryParse(pollStr, out var poll))
            settings.PollingIntervalMs = Math.Clamp(poll, 500, 10000);
        if (map.TryGetValue(nameof(AppSettings.StartWithWindows), out var startStr) && bool.TryParse(startStr, out var start))
            settings.StartWithWindows = start;
        if (map.TryGetValue(nameof(AppSettings.MinimizeToTray), out var trayStr) && bool.TryParse(trayStr, out var tray))
            settings.MinimizeToTray = tray;
        if (map.TryGetValue(nameof(AppSettings.EnableNotifications), out var notifStr) && bool.TryParse(notifStr, out var notif))
            settings.EnableNotifications = notif;
        if (map.TryGetValue(nameof(AppSettings.Theme), out var theme) && IsSupportedTheme(theme))
            settings.Theme = theme;
        if (map.TryGetValue(nameof(AppSettings.MergeShortGapSeconds), out var gapStr) && int.TryParse(gapStr, out var gap))
            settings.MergeShortGapSeconds = Math.Clamp(gap, 0, 30);
        if (map.TryGetValue(nameof(AppSettings.BreakReminderEnabled), out var brEnStr) && bool.TryParse(brEnStr, out var brEn))
            settings.BreakReminderEnabled = brEn;
        if (map.TryGetValue(nameof(AppSettings.BreakReminderIntervalMinutes), out var brIntStr) && int.TryParse(brIntStr, out var brInt))
            settings.BreakReminderIntervalMinutes = Math.Clamp(brInt, 5, 240);
        if (map.TryGetValue(nameof(AppSettings.BreakResetIdleMinutes), out var brResetStr) && int.TryParse(brResetStr, out var brReset))
            settings.BreakResetIdleMinutes = Math.Clamp(brReset, 1, 30);
        if (map.TryGetValue(nameof(AppSettings.BreakReminderMessage), out var brMsg) && !string.IsNullOrWhiteSpace(brMsg))
            settings.BreakReminderMessage = brMsg.Trim();
        if (map.TryGetValue(nameof(AppSettings.EnableOnlineCategoryLookup), out var apiCatStr) && bool.TryParse(apiCatStr, out var apiCat))
            settings.EnableOnlineCategoryLookup = apiCat;
        if (map.TryGetValue(nameof(AppSettings.CustomExcludedExecutables), out var exclJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(exclJson);
                if (parsed is not null)
                {
                    settings.CustomExcludedExecutables = parsed
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Select(NormalizeExecutable)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }
            catch
            {
                // Ignore malformed setting value and fall back to default.
            }
        }

        lock (_writeLock)
        {
            _cachedSettings = CloneSettings(settings);
        }

        return settings;
    }

    public void SaveSettings(AppSettings settings)
    {
        var entries = new Dictionary<string, string>
        {
            [nameof(AppSettings.IdleThresholdSeconds)] = Math.Clamp(settings.IdleThresholdSeconds, 30, 3600).ToString(CultureInfo.InvariantCulture),
            [nameof(AppSettings.PollingIntervalMs)] = Math.Clamp(settings.PollingIntervalMs, 500, 10000).ToString(CultureInfo.InvariantCulture),
            [nameof(AppSettings.StartWithWindows)] = settings.StartWithWindows.ToString(),
            [nameof(AppSettings.MinimizeToTray)] = settings.MinimizeToTray.ToString(),
            [nameof(AppSettings.EnableNotifications)] = settings.EnableNotifications.ToString(),
            [nameof(AppSettings.Theme)] = IsSupportedTheme(settings.Theme) ? settings.Theme : "Light",
            [nameof(AppSettings.MergeShortGapSeconds)] = Math.Clamp(settings.MergeShortGapSeconds, 0, 30).ToString(CultureInfo.InvariantCulture),
            [nameof(AppSettings.BreakReminderEnabled)] = settings.BreakReminderEnabled.ToString(),
            [nameof(AppSettings.BreakReminderIntervalMinutes)] = Math.Clamp(settings.BreakReminderIntervalMinutes, 5, 240).ToString(CultureInfo.InvariantCulture),
            [nameof(AppSettings.BreakResetIdleMinutes)] = Math.Clamp(settings.BreakResetIdleMinutes, 1, 30).ToString(CultureInfo.InvariantCulture),
            [nameof(AppSettings.BreakReminderMessage)] = string.IsNullOrWhiteSpace(settings.BreakReminderMessage)
                ? "Time to rest your eyes, stretch, and hydrate."
                : settings.BreakReminderMessage.Trim(),
            [nameof(AppSettings.EnableOnlineCategoryLookup)] = settings.EnableOnlineCategoryLookup.ToString(),
            [nameof(AppSettings.CustomExcludedExecutables)] = JsonSerializer.Serialize(
                settings.CustomExcludedExecutables
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(NormalizeExecutable)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList())
        };

        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using var tx = conn.BeginTransaction();

            foreach (var (key, value) in entries)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO Settings (Key, Value) VALUES ($k, $v)
                    ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
                    """;
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$v", value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
            _cachedSettings = null;
        }
    }

    public void OptimizeDatabase()
    {
        lock (_writeLock)
        {
            try
            {
                using var conn = _database.CreateConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA optimize;";
                cmd.ExecuteNonQuery();
            }
            catch
            {
                // Non-critical maintenance pragma.
            }
        }
    }

    private static bool IsSupportedTheme(string? theme) =>
        theme is "Dark" or "Light" or "Nord" or "Forest" or "Espresso" or "Paper";

    private static AppSettings CloneSettings(AppSettings source) => new()
    {
        IdleThresholdSeconds = source.IdleThresholdSeconds,
        PollingIntervalMs = source.PollingIntervalMs,
        StartWithWindows = source.StartWithWindows,
        MinimizeToTray = source.MinimizeToTray,
        EnableNotifications = source.EnableNotifications,
        Theme = source.Theme,
        MergeShortGapSeconds = source.MergeShortGapSeconds,
        BreakReminderEnabled = source.BreakReminderEnabled,
        BreakReminderIntervalMinutes = source.BreakReminderIntervalMinutes,
        BreakResetIdleMinutes = source.BreakResetIdleMinutes,
        BreakReminderMessage = source.BreakReminderMessage,
        EnableOnlineCategoryLookup = source.EnableOnlineCategoryLookup,
        CustomExcludedExecutables = new List<string>(source.CustomExcludedExecutables)
    };

    public void ClearAllHistory()
    {
        lock (_writeLock)
        {
            using var conn = _database.CreateConnection();
            using (var tx = conn.BeginTransaction())
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    DELETE FROM ActivityRecords;
                    DELETE FROM SystemSessions;
                    DELETE FROM Goals WHERE GoalType = 1;
                    DELETE FROM Applications;
                    DELETE FROM CategoryLookupCache;
                    DELETE FROM Settings WHERE Key = 'GoalAlertState';
                    """;
                cmd.ExecuteNonQuery();
                tx.Commit();
            }

            try
            {
                using var vacuum = conn.CreateCommand();
                vacuum.CommandText = """
                    PRAGMA wal_checkpoint(TRUNCATE);
                    VACUUM;
                    """;
                vacuum.ExecuteNonQuery();
            }
            catch
            {
                // Best-effort space reclamation.
            }
        }
    }

    public DateOnly? GetEarliestRecordedDate()
    {
        using var conn = _database.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT MIN(LocalDate) FROM ActivityRecords;";
        var val = cmd.ExecuteScalar() as string;
        return DateOnly.TryParseExact(val, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    public static List<(DateTime StartUtc, DateTime EndUtc, string LocalDate)> SplitByLocalMidnight(
        DateTime startUtc,
        DateTime endUtc,
        TimeZoneInfo timeZone)
    {
        var result = new List<(DateTime, DateTime, string)>();
        if (endUtc <= startUtc)
        {
            return result;
        }

        var cursorUtc = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc);
        var finalUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc);

        while (cursorUtc < finalUtc)
        {
            var localCursor = TimeZoneInfo.ConvertTimeFromUtc(cursorUtc, timeZone);
            var localDate = DateOnly.FromDateTime(localCursor);
            var nextMidnightLocal = DateTime.SpecifyKind(localDate.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);

            // Handle DST spring-forward invalid time safely.
            if (timeZone.IsInvalidTime(nextMidnightLocal))
            {
                nextMidnightLocal = nextMidnightLocal.AddHours(1);
            }

            var nextMidnightUtc = TimeZoneInfo.ConvertTimeToUtc(nextMidnightLocal, timeZone);
            var sliceEndUtc = nextMidnightUtc < finalUtc ? nextMidnightUtc : finalUtc;

            if (sliceEndUtc <= cursorUtc)
            {
                // Safety guard against unusual timezone edge cases.
                sliceEndUtc = finalUtc;
            }

            result.Add((cursorUtc, sliceEndUtc, localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            cursorUtc = sliceEndUtc;
        }

        return result;
    }

    public static string NormalizeExecutable(string executableName)
    {
        var trimmed = Path.GetFileName(executableName.Trim()).ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(trimmed) &&
            !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            trimmed += ".exe";
        }
        return trimmed;
    }

    private static DateTime? GetLatestRecordEndUtcInternal(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT MAX(EndUtc) FROM ActivityRecords;";
        var raw = cmd.ExecuteScalar() as string;
        return string.IsNullOrWhiteSpace(raw) ? null : FromIso(raw);
    }

    private static bool ShouldUpdateDisplayName(string existing, string candidate, string normalizedExe)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        if (string.Equals(existing, normalizedExe, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidate, normalizedExe, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return !string.Equals(existing, candidate, StringComparison.Ordinal);
    }

    private static ApplicationInfo ReadApplication(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ExecutableName = reader.GetString(1),
        DisplayName = reader.GetString(2),
        ExecutablePath = reader.IsDBNull(3) ? null : reader.GetString(3),
        FirstSeenUtc = FromIso(reader.GetString(4)),
        LastSeenUtc = FromIso(reader.GetString(5)),
        IsExcluded = reader.GetInt32(6) == 1,
        Category = reader.IsDBNull(7) ? AppCategories.Other : AppCategories.Normalize(reader.GetString(7)),
        CategorySource = reader.FieldCount > 8 && !reader.IsDBNull(8)
            ? CategorySources.Normalize(reader.GetString(8))
            : CategorySources.Auto
    };

    public static string ToIso(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    public static DateTime FromIso(string iso) =>
        DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public static string ToLocalDate(DateTime utc, TimeZoneInfo tz) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
