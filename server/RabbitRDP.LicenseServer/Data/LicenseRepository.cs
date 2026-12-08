using Microsoft.Data.Sqlite;

namespace RabbitRDP.LicenseServer.Data;

/// <summary>All SQL lives here; callers work with records, never with raw rows.</summary>
public sealed class LicenseRepository
{
    private const string DonationColumns =
        "id, email, edition, payment_id, amount_rub, source, created_at, " +
        "license_key, telegram_user_id, telegram_username, product_name, currency, emailed_at";

    private readonly Database _db;

    public LicenseRepository(Database db) => _db = db;

    public DonationRecord? FindById(string id)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {DonationColumns} FROM donations WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDonation(reader) : null;
    }

    public DonationRecord? FindByPaymentId(string paymentId)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {DonationColumns} FROM donations WHERE payment_id = $payment";
        command.Parameters.AddWithValue("$payment", paymentId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDonation(reader) : null;
    }

    /// <summary>Records that have a key and belong to the Telegram buyer.</summary>
    public IReadOnlyList<DonationRecord> ListKeysByTelegramUserId(long telegramUserId, int limit = 50)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {DonationColumns} FROM donations
            WHERE telegram_user_id = $telegram
              AND license_key IS NOT NULL
              AND license_key <> ''
            ORDER BY created_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$telegram", telegramUserId);
        command.Parameters.AddWithValue("$limit", limit);

        var result = new List<DonationRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(ReadDonation(reader));
        return result;
    }

    public DonationRecord Create(string email, string edition, string? paymentId,
        long amountRub, string source, long now)
    {
        var donation = new DonationRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Email = email,
            Edition = edition,
            PaymentId = paymentId,
            AmountRub = amountRub,
            Source = source,
            CreatedAt = now,
        };

        using var connection = _db.Open();
        InsertDonation(connection, null, donation);

        Audit(donation.Id, "issue", source, now);
        return donation;
    }

    public (DonationRecord? Donation, bool Created) CreatePaid(string provider, string paymentId,
        string email, string edition, long amountRub, long now,
        long? telegramUserId = null, string? telegramUsername = null,
        string? productName = null, string? currency = null)
    {
        using var connection = _db.Open();
        using var transaction = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT 1 FROM donations WHERE payment_id = $payment";
            check.Parameters.AddWithValue("$payment", paymentId);
            if (check.ExecuteScalar() is not null)
            {
                transaction.Rollback();
                return (FindByPaymentId(paymentId), false);
            }
        }

        var donation = new DonationRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Email = email,
            Edition = edition,
            PaymentId = paymentId,
            AmountRub = amountRub,
            Source = provider,
            CreatedAt = now,
            TelegramUserId = telegramUserId,
            TelegramUsername = telegramUsername,
            ProductName = productName,
            Currency = currency,
        };

        InsertDonation(connection, transaction, donation);
        InsertAudit(connection, transaction, donation.Id, "issue", provider, now);
        transaction.Commit();
        return (donation, true);
    }

    /// <summary>Stores the issued key; used both for new records and manual issue.</summary>
    public bool SetIssued(string id, string edition, string key, long now)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE donations
            SET edition = $edition, license_key = $key
            WHERE id = $id AND (license_key IS NULL OR license_key = '')
            """;
        command.Parameters.AddWithValue("$edition", edition);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$id", id);
        var updated = command.ExecuteNonQuery() > 0;
        if (updated)
            InsertAudit(connection, null, id, "issue-key", edition, now);
        return updated;
    }

    public void SetEmailedAt(string id, long now)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE donations SET emailed_at = $now WHERE id = $id";
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void UpdateEmail(string id, string email)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE donations SET email = $email WHERE id = $id";
        command.Parameters.AddWithValue("$email", email);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<DonationRecord> List(string? query, string? edition,
        int offset, int limit)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        var where = BuildWhere(query, edition, command);
        command.CommandText = $"""
            SELECT {DonationColumns} FROM donations
            {where}
            ORDER BY created_at DESC
            LIMIT $limit OFFSET $offset
            """;
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);

        var result = new List<DonationRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add(ReadDonation(reader));
        return result;
    }

    public int Count(string? query, string? edition)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        var where = BuildWhere(query, edition, command);
        command.CommandText = $"SELECT COUNT(*) FROM donations {where}";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public DonationStats GetStats()
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*),
                   COALESCE(SUM(CASE WHEN edition = 'pro' THEN 1 ELSE 0 END), 0),
                   COALESCE(SUM(CASE WHEN edition = 'vip' THEN 1 ELSE 0 END), 0),
                   COALESCE(SUM(amount_rub), 0)
            FROM donations
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return new DonationStats(0, 0, 0, 0);
        return new DonationStats(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
            reader.GetInt64(3));
    }

    public void Audit(string? donationId, string action, string? details, long now)
    {
        using var connection = _db.Open();
        InsertAudit(connection, null, donationId, action, details, now);
    }

    public IReadOnlyList<AuditRecord> ListAudit(string? donationId)
    {
        using var connection = _db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = donationId is null
            ? "SELECT id, donation_id, action, created_at, details FROM donation_audit ORDER BY created_at DESC LIMIT 200"
            : "SELECT id, donation_id, action, created_at, details FROM donation_audit WHERE donation_id = $id ORDER BY created_at DESC";
        if (donationId is not null)
            command.Parameters.AddWithValue("$id", donationId);

        var result = new List<AuditRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new AuditRecord
            {
                Id = reader.GetString(0),
                DonationId = reader.IsDBNull(1) ? null : reader.GetString(1),
                Action = reader.GetString(2),
                CreatedAt = reader.GetInt64(3),
                Details = reader.IsDBNull(4) ? null : reader.GetString(4),
            });
        }
        return result;
    }

    private static void InsertDonation(SqliteConnection connection,
        SqliteTransaction? transaction, DonationRecord donation)
    {
        using var command = connection.CreateCommand();
        if (transaction is not null)
            command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO donations (id, email, edition, payment_id, amount_rub, source, created_at,
                                   license_key, telegram_user_id, telegram_username, product_name,
                                   currency, emailed_at)
            VALUES ($id, $email, $edition, $payment, $amount, $source, $now,
                    $key, $telegram, $username, $product, $currency, $emailed)
            """;
        command.Parameters.AddWithValue("$id", donation.Id);
        command.Parameters.AddWithValue("$email", donation.Email);
        command.Parameters.AddWithValue("$edition", donation.Edition);
        command.Parameters.AddWithValue("$payment", (object?)donation.PaymentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$amount", donation.AmountRub);
        command.Parameters.AddWithValue("$source", donation.Source);
        command.Parameters.AddWithValue("$now", donation.CreatedAt);
        command.Parameters.AddWithValue("$key", (object?)donation.LicenseKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$telegram", (object?)donation.TelegramUserId ?? DBNull.Value);
        command.Parameters.AddWithValue("$username", (object?)donation.TelegramUsername ?? DBNull.Value);
        command.Parameters.AddWithValue("$product", (object?)donation.ProductName ?? DBNull.Value);
        command.Parameters.AddWithValue("$currency", (object?)donation.Currency ?? DBNull.Value);
        command.Parameters.AddWithValue("$emailed", (object?)donation.EmailedAt ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static string BuildWhere(string? query, string? edition, SqliteCommand command)
    {
        var clauses = new List<string>();
        if (!string.IsNullOrWhiteSpace(query))
        {
            clauses.Add("(id LIKE $query OR email LIKE $query OR telegram_username LIKE $query OR product_name LIKE $query)");
            command.Parameters.AddWithValue("$query", $"%{query.Trim()}%");
        }
        if (!string.IsNullOrWhiteSpace(edition))
        {
            clauses.Add("edition = $edition");
            command.Parameters.AddWithValue("$edition", edition.Trim());
        }
        return clauses.Count == 0 ? "" : "WHERE " + string.Join(" AND ", clauses);
    }

    private static void InsertAudit(SqliteConnection connection, SqliteTransaction? transaction,
        string? donationId, string action, string? details, long now)
    {
        using var command = connection.CreateCommand();
        if (transaction is not null)
            command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO donation_audit (id, donation_id, action, created_at, details)
            VALUES ($id, $donation, $action, $now, $details)
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$donation", (object?)donationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$details", (object?)details ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static DonationRecord ReadDonation(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Email = reader.GetString(1),
        Edition = reader.GetString(2),
        PaymentId = reader.IsDBNull(3) ? null : reader.GetString(3),
        AmountRub = reader.GetInt64(4),
        Source = reader.GetString(5),
        CreatedAt = reader.GetInt64(6),
        LicenseKey = reader.IsDBNull(7) ? null : reader.GetString(7),
        TelegramUserId = reader.IsDBNull(8) ? null : reader.GetInt64(8),
        TelegramUsername = reader.IsDBNull(9) ? null : reader.GetString(9),
        ProductName = reader.IsDBNull(10) ? null : reader.GetString(10),
        Currency = reader.IsDBNull(11) ? null : reader.GetString(11),
        EmailedAt = reader.IsDBNull(12) ? null : reader.GetInt64(12),
    };
}
