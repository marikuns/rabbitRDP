using Microsoft.Data.Sqlite;
using RabbitRDP.LicenseServer.Data;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class SchemaMigrationTests
{
    private static readonly string[] ExpectedColumns =
    {
        "license_key", "telegram_user_id", "telegram_username", "product_name", "currency",
        "emailed_at",
    };

    [Fact]
    public void Bootstrap_is_idempotent_and_adds_the_new_columns()
    {
        var path = TempDatabasePath();

        _ = new Database(path);
        _ = new Database(path);

        var columns = ReadColumns(path);
        foreach (var expected in ExpectedColumns)
            Assert.Contains(expected, columns);
    }

    [Fact]
    public void Existing_records_survive_the_migration_without_a_key()
    {
        var path = TempDatabasePath();

        // Simulate the pre-Tribute schema and one already stored donation.
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE donations (
                    id TEXT NOT NULL PRIMARY KEY,
                    email TEXT NOT NULL,
                    edition TEXT NOT NULL,
                    payment_id TEXT UNIQUE,
                    amount_rub INTEGER NOT NULL DEFAULT 0,
                    source TEXT NOT NULL,
                    created_at INTEGER NOT NULL
                );
                INSERT INTO donations (id, email, edition, payment_id, amount_rub, source, created_at)
                VALUES ('legacy', 'old@example.com', 'pro', 'pay-old', 500, 'admin', 1700000000);
                """;
            command.ExecuteNonQuery();
        }

        _ = new Database(path);

        var repository = new LicenseRepository(new Database(path));
        var record = repository.FindById("legacy");

        Assert.NotNull(record);
        Assert.Equal("old@example.com", record!.Email);
        Assert.Null(record.LicenseKey);
        Assert.Null(record.TelegramUserId);
        Assert.Null(record.EmailedAt);
        Assert.Equal(1, repository.Count(null, "pro"));
    }

    [Fact]
    public void Repository_round_trips_the_new_fields()
    {
        var repository = new LicenseRepository(new Database(TempDatabasePath()));
        var (donation, created) = repository.CreatePaid("tribute", "tribute:product:1",
            "", "vip", 1500, 1700000000, telegramUserId: 4242,
            telegramUsername: "buyer", productName: "RabbitRDP VIP", currency: "rub");

        Assert.True(created);
        Assert.NotNull(donation);
        Assert.True(repository.SetIssued(donation!.Id, "vip", "RBRDP-TEST", 1700000001));
        repository.SetEmailedAt(donation.Id, 1700000002);

        var stored = repository.FindByPaymentId("tribute:product:1");
        Assert.NotNull(stored);
        Assert.Equal("RBRDP-TEST", stored!.LicenseKey);
        Assert.Equal(4242, stored.TelegramUserId);
        Assert.Equal("buyer", stored.TelegramUsername);
        Assert.Equal("RabbitRDP VIP", stored.ProductName);
        Assert.Equal("rub", stored.Currency);
        Assert.Equal(1700000002, stored.EmailedAt);

        var keys = repository.ListKeysByTelegramUserId(4242);
        Assert.Single(keys);
        Assert.Empty(repository.ListKeysByTelegramUserId(9999));
    }

    private static string TempDatabasePath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "rabbitrdp-schema-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "license-server.db");
    }

    private static HashSet<string> ReadColumns(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(donations)";

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            columns.Add(reader.GetString(1));
        return columns;
    }
}
