using Microsoft.Data.Sqlite;
using ScreenTime.Core.Tracking;

namespace ScreenTime.Core.Data;

public sealed class ScreenTimeDatabase
{
    public string DatabasePath { get; }
    public string ConnectionString { get; }

    public ScreenTimeDatabase(string? databasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            var appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScreenTime");
            Directory.CreateDirectory(appDataDir);
            DatabasePath = Path.Combine(appDataDir, "screentime.db");
        }
        else
        {
            DatabasePath = databasePath;
            var dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            DefaultTimeout = 10
        };
        ConnectionString = builder.ToString();
    }

    public SqliteConnection CreateConnection()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();

        using var pragma = conn.CreateCommand();
        pragma.CommandText = """
            PRAGMA foreign_keys = ON;
            PRAGMA busy_timeout = 5000;
            PRAGMA synchronous = NORMAL;
            """;
        pragma.ExecuteNonQuery();
        return conn;
    }

    public void Initialize()
    {
        using var conn = CreateConnection();
        using var walCmd = conn.CreateCommand();
        walCmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            """;
        walCmd.ExecuteNonQuery();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Applications (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ExecutableName TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL,
                ExecutablePath TEXT NULL,
                FirstSeenUtc TEXT NOT NULL,
                LastSeenUtc TEXT NOT NULL,
                IsExcluded INTEGER NOT NULL DEFAULT 0,
                Category TEXT NOT NULL DEFAULT 'Other'
            );

            CREATE TABLE IF NOT EXISTS ActivityRecords (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Kind INTEGER NOT NULL,
                ApplicationId INTEGER NULL,
                StartUtc TEXT NOT NULL,
                EndUtc TEXT NOT NULL,
                DurationSeconds REAL NOT NULL,
                LocalDate TEXT NOT NULL,
                SessionGroupId TEXT NOT NULL,
                IsContinuation INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (ApplicationId) REFERENCES Applications(Id) ON DELETE SET NULL
            );

            CREATE INDEX IF NOT EXISTS IX_ActivityRecords_LocalDate
                ON ActivityRecords(LocalDate, Kind);

            CREATE INDEX IF NOT EXISTS IX_ActivityRecords_AppDate
                ON ActivityRecords(ApplicationId, LocalDate);

            CREATE INDEX IF NOT EXISTS IX_ActivityRecords_StartEnd
                ON ActivityRecords(StartUtc, EndUtc);

            CREATE INDEX IF NOT EXISTS IX_ActivityRecords_EndUtc
                ON ActivityRecords(EndUtc);

            CREATE INDEX IF NOT EXISTS IX_ActivityRecords_SessionGroup
                ON ActivityRecords(SessionGroupId, Kind, EndUtc);

            CREATE TABLE IF NOT EXISTS SystemSessions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Kind INTEGER NOT NULL,
                StartReason TEXT NOT NULL,
                EndReason TEXT NULL,
                StartUtc TEXT NOT NULL,
                EndUtc TEXT NULL,
                LocalDate TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_SystemSessions_LocalDate
                ON SystemSessions(LocalDate, StartUtc);

            CREATE TABLE IF NOT EXISTS Goals (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                GoalType INTEGER NOT NULL,
                ApplicationId INTEGER NULL,
                DailyLimitMinutes INTEGER NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                NotifyOnWarning INTEGER NOT NULL DEFAULT 1,
                NotifyOnExceeded INTEGER NOT NULL DEFAULT 1,
                UpdatedUtc TEXT NOT NULL,
                FOREIGN KEY (ApplicationId) REFERENCES Applications(Id) ON DELETE CASCADE
            );

            CREATE UNIQUE INDEX IF NOT EXISTS UX_Goals_TypeApp
                ON Goals(GoalType, COALESCE(ApplicationId, -1));

            CREATE TABLE IF NOT EXISTS Settings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        EnsureApplicationCategoryColumn(conn);

        using var verCmd = conn.CreateCommand();
        verCmd.CommandText = "PRAGMA user_version = 2;";
        verCmd.ExecuteNonQuery();
    }

    private static void EnsureApplicationCategoryColumn(SqliteConnection conn)
    {
        bool hasCategory = false;
        using (var info = conn.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(Applications);";
            using var r = info.ExecuteReader();
            while (r.Read())
            {
                if (string.Equals(r.GetString(1), "Category", StringComparison.OrdinalIgnoreCase))
                {
                    hasCategory = true;
                    break;
                }
            }
        }

        if (hasCategory)
        {
            return;
        }

        using var tx = conn.BeginTransaction();
        using (var alter = conn.CreateCommand())
        {
            alter.Transaction = tx;
            alter.CommandText = "ALTER TABLE Applications ADD COLUMN Category TEXT NOT NULL DEFAULT 'Other';";
            alter.ExecuteNonQuery();
        }

        var existingApps = new List<(long Id, string Exe, string Display)>();
        using (var sel = conn.CreateCommand())
        {
            sel.Transaction = tx;
            sel.CommandText = "SELECT Id, ExecutableName, DisplayName FROM Applications;";
            using var r = sel.ExecuteReader();
            while (r.Read())
            {
                existingApps.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
            }
        }

        foreach (var (id, exe, display) in existingApps)
        {
            var inferred = ApplicationCategoryResolver.InferCategory(exe, display);
            if (!string.Equals(inferred, AppCategories.Other, StringComparison.Ordinal))
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE Applications SET Category = $cat WHERE Id = $id;";
                upd.Parameters.AddWithValue("$cat", inferred);
                upd.Parameters.AddWithValue("$id", id);
                upd.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }
}
