using BuildingManagementSystem.Models;
using Microsoft.Data.Sqlite;

namespace BuildingManagementSystem.Persistence;

public sealed class BuildingDatabase
{
    private readonly string _connectionString;

    public BuildingDatabase()
    {
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BuildingManagementSystem");
        Directory.CreateDirectory(dataDirectory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, "building-management.db"),
            ForeignKeys = true
        }.ToString();
        Migrate();
    }

    public bool HasAdministrator()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM Users)";
        return Convert.ToInt32(command.ExecuteScalar()) == 1;
    }

    public bool CreateAdministrator(string username, byte[] salt, byte[] passwordHash)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (Username, Salt, PasswordHash)
            SELECT $username, $salt, $hash
            WHERE NOT EXISTS (SELECT 1 FROM Users)
            """;
        command.Parameters.AddWithValue("$username", username);
        command.Parameters.AddWithValue("$salt", salt);
        command.Parameters.AddWithValue("$hash", passwordHash);
        return command.ExecuteNonQuery() == 1;
    }

    public (byte[] Salt, byte[] Hash)? GetCredentials(string username)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Salt, PasswordHash FROM Users WHERE Username = $username COLLATE NOCASE";
        command.Parameters.AddWithValue("$username", username);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ((byte[])reader["Salt"], (byte[])reader["PasswordHash"]) : null;
    }

    public IReadOnlyList<Office> GetOffices(string? search = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT o.Id, o.Code, o.Block, o.Floor, o.Area, o.MonthlyRent, o.VatEnabled, o.VatRate, o.Notes,
                   t.Id AS TenantId, t.Name AS TenantName, t.Phone, t.Email, t.IdentityNumber,
                   t.AgreementStartDate, t.AgreementEndDate, t.AgreementDurationMonths,
                   t.LastPaidDate, t.NextDueDate, t.TenantNotes
            FROM Offices o
            LEFT JOIN Tenants t ON t.OfficeId = o.Id AND t.IsRemoved = 0
            WHERE $search = '' OR o.Code LIKE $pattern OR o.Block LIKE $pattern
                OR o.Floor LIKE $pattern OR t.Name LIKE $pattern
            ORDER BY o.Block, o.Floor, o.Code
            """;
        command.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        command.Parameters.AddWithValue("$pattern", $"%{search?.Trim() ?? ""}%");
        using var reader = command.ExecuteReader();
        var offices = new List<Office>();
        while (reader.Read())
        {
            Tenant? tenant = reader.IsDBNull(reader.GetOrdinal("TenantId")) ? null : new Tenant(
                reader.GetInt32(reader.GetOrdinal("TenantId")),
                reader.GetInt32(reader.GetOrdinal("Id")),
                reader.GetString(reader.GetOrdinal("TenantName")),
                reader.GetString(reader.GetOrdinal("Phone")),
                reader.GetString(reader.GetOrdinal("Email")),
                reader.GetString(reader.GetOrdinal("IdentityNumber")),
                DateOnly.Parse(reader.GetString(reader.GetOrdinal("AgreementStartDate"))),
                DateOnly.Parse(reader.GetString(reader.GetOrdinal("AgreementEndDate"))),
                reader.GetInt32(reader.GetOrdinal("AgreementDurationMonths")),
                ReadDate(reader, "LastPaidDate"),
                ReadDate(reader, "NextDueDate"),
                reader.GetString(reader.GetOrdinal("TenantNotes")));
            var rent = reader.GetDecimal(reader.GetOrdinal("MonthlyRent"));
            var vatEnabled = reader.GetInt32(reader.GetOrdinal("VatEnabled")) == 1;
            var vatRate = reader.GetDecimal(reader.GetOrdinal("VatRate"));
            offices.Add(new Office(
                reader.GetInt32(reader.GetOrdinal("Id")),
                reader.GetString(reader.GetOrdinal("Code")),
                reader.GetString(reader.GetOrdinal("Block")),
                reader.GetString(reader.GetOrdinal("Floor")),
                reader.GetDecimal(reader.GetOrdinal("Area")),
                rent,
                vatEnabled,
                vatRate,
                reader.GetString(reader.GetOrdinal("Notes")),
                tenant,
                vatEnabled ? rent * vatRate / 100 : 0));
        }
        return offices;
    }

    public int SaveOffice(int? id, string code, string block, string floor, decimal area,
        decimal rent, bool vatEnabled, decimal vatRate, string notes)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = id.HasValue
            ? """
              UPDATE Offices SET Code=$code, Block=$block, Floor=$floor, Area=$area, MonthlyRent=$rent,
                  VatEnabled=$vatEnabled, VatRate=$vatRate, Notes=$notes WHERE Id=$id
              """
            : """
              INSERT INTO Offices (Code, Block, Floor, Area, MonthlyRent, VatEnabled, VatRate, Notes)
              VALUES ($code, $block, $floor, $area, $rent, $vatEnabled, $vatRate, $notes);
              SELECT last_insert_rowid();
              """;
        AddOfficeParameters(command, code, block, floor, area, rent, vatEnabled, vatRate, notes);
        if (id.HasValue)
        {
            command.Parameters.AddWithValue("$id", id.Value);
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The selected office no longer exists.");
            return id.Value;
        }
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public void DeleteOffice(int id)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var backup = connection.CreateCommand())
        {
            backup.Transaction = transaction;
            backup.CommandText = """
                INSERT INTO DeletedOfficeBackups (OfficeId, Code, Block, Floor, Area, MonthlyRent,
                    VatEnabled, VatRate, Notes, DeletedAt)
                SELECT Id, Code, Block, Floor, Area, MonthlyRent, VatEnabled, VatRate, Notes, $deletedAt
                FROM Offices WHERE Id=$id
                """;
            backup.Parameters.AddWithValue("$deletedAt", DateTimeOffset.UtcNow.ToString("O"));
            backup.Parameters.AddWithValue("$id", id);
            if (backup.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The selected office no longer exists.");
        }
        using (var remove = connection.CreateCommand())
        {
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM Offices WHERE Id=$id";
            remove.Parameters.AddWithValue("$id", id);
            remove.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void SaveTenant(int officeId, string name, string phone, string email, string identityNumber,
        DateOnly startDate, DateOnly endDate, string notes)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Tenants (OfficeId, Name, Phone, Email, IdentityNumber, AgreementStartDate,
                AgreementEndDate, AgreementDurationMonths, TenantNotes)
            VALUES ($officeId, $name, $phone, $email, $identityNumber, $startDate, $endDate,
                $duration, $notes)
            ON CONFLICT(OfficeId) WHERE IsRemoved = 0 DO UPDATE SET
                Name=excluded.Name, Phone=excluded.Phone, Email=excluded.Email,
                IdentityNumber=excluded.IdentityNumber, AgreementStartDate=excluded.AgreementStartDate,
                AgreementEndDate=excluded.AgreementEndDate,
                AgreementDurationMonths=excluded.AgreementDurationMonths, TenantNotes=excluded.TenantNotes
            """;
        command.Parameters.AddWithValue("$officeId", officeId);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$phone", phone);
        command.Parameters.AddWithValue("$email", email);
        command.Parameters.AddWithValue("$identityNumber", identityNumber);
        command.Parameters.AddWithValue("$startDate", startDate.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$endDate", endDate.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$duration", Math.Max(1, (endDate.Year - startDate.Year) * 12 + endDate.Month - startDate.Month));
        command.Parameters.AddWithValue("$notes", notes);
        command.ExecuteNonQuery();
    }

    public void RemoveTenant(int officeId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Tenants SET IsRemoved=1 WHERE OfficeId=$officeId AND IsRemoved=0";
        command.Parameters.AddWithValue("$officeId", officeId);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("This office has no current tenant to remove.");
    }

    public void RecordPayment(int officeId, decimal amount, DateOnly paidDate, int periodMonths, string notes)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        int tenantId;
        using (var tenant = connection.CreateCommand())
        {
            tenant.Transaction = transaction;
            tenant.CommandText = "SELECT Id FROM Tenants WHERE OfficeId=$officeId AND IsRemoved=0";
            tenant.Parameters.AddWithValue("$officeId", officeId);
            var result = tenant.ExecuteScalar();
            if (result is null)
                throw new InvalidOperationException("Add a current tenant before recording a payment.");
            tenantId = Convert.ToInt32(result);
        }
        using (var payment = connection.CreateCommand())
        {
            payment.Transaction = transaction;
            payment.CommandText = """
                INSERT INTO Payments (OfficeId, TenantId, Amount, PaidDate, PeriodMonths, Notes)
                VALUES ($officeId, $tenantId, $amount, $paidDate, $periodMonths, $notes)
                """;
            payment.Parameters.AddWithValue("$officeId", officeId);
            payment.Parameters.AddWithValue("$tenantId", tenantId);
            payment.Parameters.AddWithValue("$amount", amount);
            payment.Parameters.AddWithValue("$paidDate", paidDate.ToString("yyyy-MM-dd"));
            payment.Parameters.AddWithValue("$periodMonths", periodMonths);
            payment.Parameters.AddWithValue("$notes", notes);
            payment.ExecuteNonQuery();
        }
        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE Tenants SET LastPaidDate=$paidDate, NextDueDate=$nextDueDate WHERE Id=$tenantId
                """;
            update.Parameters.AddWithValue("$paidDate", paidDate.ToString("yyyy-MM-dd"));
            update.Parameters.AddWithValue("$nextDueDate", paidDate.AddMonths(periodMonths).ToString("yyyy-MM-dd"));
            update.Parameters.AddWithValue("$tenantId", tenantId);
            update.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public IReadOnlyList<Payment> GetPayments(int officeId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Amount, PaidDate, PeriodMonths, Notes FROM Payments
            WHERE OfficeId=$officeId ORDER BY PaidDate DESC, Id DESC LIMIT 50
            """;
        command.Parameters.AddWithValue("$officeId", officeId);
        using var reader = command.ExecuteReader();
        var payments = new List<Payment>();
        while (reader.Read())
            payments.Add(new Payment(reader.GetInt32(0), reader.GetDecimal(1),
                DateOnly.Parse(reader.GetString(2)), reader.GetInt32(3), reader.GetString(4)));
        return payments;
    }

    public DashboardSummary GetDashboard()
    {
        var offices = GetOffices();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(Amount), 0) FROM Payments
            WHERE substr(PaidDate, 1, 7)=$month
            """;
        command.Parameters.AddWithValue("$month", DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM"));
        var collected = Convert.ToDecimal(command.ExecuteScalar());
        var occupied = offices.Count(o => o.IsOccupied);
        return new DashboardSummary(
            offices.Count,
            occupied,
            offices.Count - occupied,
            offices.Count == 0 ? 0 : (decimal)occupied / offices.Count * 100,
            offices.Where(o => o.IsOccupied).Sum(o => o.MonthlyRent),
            offices.Where(o => o.IsOccupied).Sum(o => o.VatAmount),
            offices.Sum(o => o.ContractValue),
            collected,
            offices.Count(o => o.Status is "Agreement expired" or "Expires soon" or "Rent overdue"));
    }

    public string GetSetting(string key, string fallback)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Settings WHERE Key=$key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string ?? fallback;
    }

    public void SaveSetting(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Settings (Key, Value) VALUES ($key, $value)
            ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Migrate()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Users (
                Id INTEGER PRIMARY KEY,
                Username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                Salt BLOB NOT NULL,
                PasswordHash BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS Offices (
                Id INTEGER PRIMARY KEY,
                Code TEXT NOT NULL UNIQUE COLLATE NOCASE,
                Block TEXT NOT NULL DEFAULT '',
                Floor TEXT NOT NULL DEFAULT '',
                Area REAL NOT NULL DEFAULT 0,
                MonthlyRent REAL NOT NULL DEFAULT 0,
                VatEnabled INTEGER NOT NULL DEFAULT 0,
                VatRate REAL NOT NULL DEFAULT 0,
                Notes TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS Tenants (
                Id INTEGER PRIMARY KEY,
                OfficeId INTEGER NOT NULL REFERENCES Offices(Id) ON DELETE CASCADE,
                Name TEXT NOT NULL,
                Phone TEXT NOT NULL DEFAULT '',
                Email TEXT NOT NULL DEFAULT '',
                IdentityNumber TEXT NOT NULL DEFAULT '',
                AgreementStartDate TEXT NOT NULL,
                AgreementEndDate TEXT NOT NULL,
                AgreementDurationMonths INTEGER NOT NULL,
                LastPaidDate TEXT NULL,
                NextDueDate TEXT NULL,
                TenantNotes TEXT NOT NULL DEFAULT '',
                IsRemoved INTEGER NOT NULL DEFAULT 0
            );
            CREATE UNIQUE INDEX IF NOT EXISTS UX_Tenants_CurrentOffice
                ON Tenants(OfficeId) WHERE IsRemoved=0;
            CREATE TABLE IF NOT EXISTS Payments (
                Id INTEGER PRIMARY KEY,
                OfficeId INTEGER NOT NULL REFERENCES Offices(Id) ON DELETE CASCADE,
                TenantId INTEGER NOT NULL REFERENCES Tenants(Id) ON DELETE CASCADE,
                Amount REAL NOT NULL CHECK(Amount > 0),
                PaidDate TEXT NOT NULL,
                PeriodMonths INTEGER NOT NULL CHECK(PeriodMonths > 0),
                Notes TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS DeletedOfficeBackups (
                Id INTEGER PRIMARY KEY,
                OfficeId INTEGER NOT NULL,
                Code TEXT NOT NULL,
                Block TEXT NOT NULL,
                Floor TEXT NOT NULL,
                Area REAL NOT NULL,
                MonthlyRent REAL NOT NULL,
                VatEnabled INTEGER NOT NULL,
                VatRate REAL NOT NULL,
                Notes TEXT NOT NULL,
                DeletedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
            PRAGMA user_version = 1;
            """;
        command.ExecuteNonQuery();
    }

    private static DateOnly? ReadDate(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : DateOnly.Parse(reader.GetString(ordinal));
    }

    private static void AddOfficeParameters(SqliteCommand command, string code, string block, string floor,
        decimal area, decimal rent, bool vatEnabled, decimal vatRate, string notes)
    {
        command.Parameters.AddWithValue("$code", code);
        command.Parameters.AddWithValue("$block", block);
        command.Parameters.AddWithValue("$floor", floor);
        command.Parameters.AddWithValue("$area", area);
        command.Parameters.AddWithValue("$rent", rent);
        command.Parameters.AddWithValue("$vatEnabled", vatEnabled ? 1 : 0);
        command.Parameters.AddWithValue("$vatRate", vatRate);
        command.Parameters.AddWithValue("$notes", notes);
    }
}
