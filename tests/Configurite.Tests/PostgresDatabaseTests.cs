using Configurite.Postgres;
using FluentAssertions;
using Npgsql;

namespace Configurite.Tests;

/// <summary>
/// EN: Runs only when <c>CONFIGURITE_TEST_POSTGRES</c> holds a connection string; skipped otherwise.
/// TR: Yalnız <c>CONFIGURITE_TEST_POSTGRES</c> bir bağlantı dizesi içeriyorsa çalışır, yoksa atlanır.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string VariableName = "CONFIGURITE_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariableName)))
        {
            Skip = $"{VariableName} is not set.";
        }
    }
}

/// <summary>
/// EN: Round trips against a real PostgreSQL server. Each test works in its own schema and drops it.
/// TR: Gerçek bir PostgreSQL sunucusuyla çalışan testler. Her test kendi şemasını kullanır ve siler.
/// </summary>
public sealed class PostgresDatabaseTests : IDisposable
{
    private readonly string _connectionString =
        Environment.GetEnvironmentVariable(PostgresFactAttribute.VariableName) ?? string.Empty;

    private readonly string _schema = $"configurite_test_{Guid.NewGuid():N}";

    public void Dispose()
    {
        if (!string.IsNullOrWhiteSpace(_connectionString))
        {
            Execute($"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE;");
        }
    }

    [PostgresFact]
    public void Upsert_GlobalKeyTwice_ReplacesTheRow()
    {
        var store = new PostgresConfiguriteStore(_connectionString, _schema);
        store.EnsureSchema();

        store.Upsert("Auth:ApiKey", "old", isEncrypted: false, environment: null);
        store.Upsert("Auth:ApiKey", "new", isEncrypted: true, environment: null);
        store.Upsert("Auth:ApiKey", "dev-old", isEncrypted: false, environment: "Development");
        store.Upsert("Auth:ApiKey", "dev-new", isEncrypted: false, environment: "Development");

        ReadValues().Should().Equal("new", "dev-new");
        store.ReadAll(null)["Auth:ApiKey"].Value.Should().Be("new");
        store.ReadAll("Development")["Auth:ApiKey"].Value.Should().Be("dev-new");
        store.Delete("Auth:ApiKey", null).Should().Be(1);
    }

    [PostgresFact]
    public void EnsureSchema_V2DatabaseWithDuplicates_KeepsLastWrittenValue()
    {
        CreateV2DatabaseWithDuplicates();

        var store = new PostgresConfiguriteStore(_connectionString, _schema);
        store.EnsureSchema();
        store.EnsureSchema(); // idempotent

        ReadValues().Should().Equal("third", "other", "dev");
        store.ReadMetadata("SchemaVersion").Should().Be("3");

        store.Upsert("Secret", "fourth", isEncrypted: false, environment: null);
        ReadValues().Should().Equal("fourth", "other", "dev");
    }

    [PostgresFact]
    public async Task EnsureSchema_ConcurrentUpgrade_Succeeds()
    {
        CreateV2DatabaseWithDuplicates();

        var upgrades = Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => new PostgresConfiguriteStore(_connectionString, _schema).EnsureSchema()));
        await Task.WhenAll(upgrades);

        ReadValues().Should().Equal("third", "other", "dev");
    }

    private void CreateV2DatabaseWithDuplicates()
    {
        // EN: Start from the current schema and take the v3 index away: that is the v2 layout.
        // TR: Güncel şemadan başlayıp v3 indeksini kaldır: geriye v2 düzeni kalır.
        new PostgresConfiguriteStore(_connectionString, _schema).EnsureSchema();
        Execute($"""
            DROP INDEX "{_schema}".ux_configuration_global_key;
            UPDATE "{_schema}".metadata SET value = '2' WHERE key = 'SchemaVersion';
            INSERT INTO "{_schema}".configuration (key, value, environment) VALUES
                ('Secret', 'first', NULL), ('Secret', 'second', NULL), ('Secret', 'third', NULL),
                ('Other', 'other', NULL), ('Secret', 'dev', 'Development');
            """);
    }

    private void Execute(string sql)
    {
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private List<string> ReadValues()
    {
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT value FROM \"{_schema}\".configuration ORDER BY id;";
        using var reader = cmd.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }
}
