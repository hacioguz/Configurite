using Configurite.Storage;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace Configurite.Tests;

/// <summary>
/// EN: A global key (no environment) must have exactly one row. Earlier releases added a new row on
///     every update, which left old values, including old secrets, in the database.
/// TR: Global bir anahtarın (ortamı olmayan) tek bir satırı olmalı. Önceki sürümler her güncellemede
///     yeni satır ekliyor, eski değerleri, dolayısıyla eski sırları veritabanında bırakıyordu.
/// </summary>
public sealed class GlobalKeyUniquenessTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"configurite-global-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public void Upsert_GlobalKeyTwice_ReplacesTheRow()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();

        store.Upsert("Auth:ApiKey", "old", isEncrypted: false, environment: null);
        store.Upsert("Auth:ApiKey", "new", isEncrypted: true, environment: null);
        store.Upsert("Auth:ApiKey", "dev-old", isEncrypted: false, environment: "Development");
        store.Upsert("Auth:ApiKey", "dev-new", isEncrypted: false, environment: "Development");

        ReadValues().Should().Equal("new", "dev-new");
        store.TryGet("Auth:ApiKey", null, out var entry).Should().BeTrue();
        entry.Value.Should().Be("new");
        entry.IsEncrypted.Should().BeTrue();
    }

    [Fact]
    public void EnsureSchema_V2DatabaseWithDuplicates_KeepsLastWrittenValue()
    {
        CreateV2DatabaseWithDuplicates();

        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.EnsureSchema(); // idempotent

        ReadValues().Should().Equal("third", "other", "dev");
        store.ReadMetadata("SchemaVersion").Should().Be("3");

        store.Upsert("Secret", "fourth", isEncrypted: false, environment: null);
        ReadValues().Should().Equal("fourth", "other", "dev");
    }

    private void CreateV2DatabaseWithDuplicates()
    {
        Execute("""
            CREATE TABLE Configuration (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Key TEXT NOT NULL, Value TEXT NOT NULL,
                IsEncrypted INTEGER NOT NULL DEFAULT 0,
                Environment TEXT,
                CreatedUtc TEXT NOT NULL DEFAULT (datetime('now')),
                UpdatedUtc TEXT NOT NULL DEFAULT (datetime('now')),
                UNIQUE(Key, Environment));
            CREATE TABLE Metadata (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
            INSERT INTO Metadata(Key, Value) VALUES ('SchemaVersion', '2');
            INSERT INTO Configuration(Key, Value, Environment) VALUES
                ('Secret', 'first', NULL), ('Secret', 'second', NULL), ('Secret', 'third', NULL),
                ('Other', 'other', NULL), ('Secret', 'dev', 'Development');
            """);
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private List<string> ReadValues()
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Configuration ORDER BY Id;";
        using var reader = cmd.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }
}
