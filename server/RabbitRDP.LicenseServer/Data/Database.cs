using Microsoft.Data.Sqlite;

namespace RabbitRDP.LicenseServer.Data;

/// <summary>SQLite database with an idempotent schema bootstrap.</summary>
public sealed class Database
{
    private readonly string _connectionString;

    public Database(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        var directory = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
        }.ToString();

        EnsureSchema();
    }

    public string Path { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void EnsureSchema()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;

            -- The activation/HWID/trial model was removed; real customer data was
            -- never migrated, so the old tables are dropped on upgrade.
            DROP TABLE IF EXISTS activations;
            DROP TABLE IF EXISTS trials;
            DROP TABLE IF EXISTS licenses;
            DROP TABLE IF EXISTS revocations;
            DROP TABLE IF EXISTS orders;
            DROP TABLE IF EXISTS audit;

            CREATE TABLE IF NOT EXISTS donations (
                id TEXT NOT NULL PRIMARY KEY,
                email TEXT NOT NULL,
                edition TEXT NOT NULL,
                payment_id TEXT UNIQUE,
                amount_rub INTEGER NOT NULL DEFAULT 0,
                source TEXT NOT NULL,
                created_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS donation_audit (
                id TEXT NOT NULL PRIMARY KEY,
                donation_id TEXT NULL,
                action TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                details TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_donations_created ON donations (created_at);
            CREATE INDEX IF NOT EXISTS ix_donations_edition ON donations (edition);
            CREATE INDEX IF NOT EXISTS ix_donation_audit_donation ON donation_audit (donation_id, created_at);
            """;
        command.ExecuteNonQuery();
    }
}
