using Microsoft.Data.Sqlite;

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
            Cache = SqliteCacheMode.Shared,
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
                IsExcluded INTEGER NOT NULL DEFAULT 0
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
    }
}
