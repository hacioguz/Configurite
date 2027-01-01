using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Configurite.Internal;

/// <summary>
/// EN: Creates the Configurite schema (tables, indexes, metadata) on a SQLite database.
///     Idempotent — safe to run on every startup.
/// TR: Configurite şemasını (tablolar, indeksler, meta veri) SQLite veritabanında oluşturur.
///     Idempotent — her başlatmada güvenle çağrılabilir.
/// </summary>
internal static class SchemaInitializer
{
    /// <summary>
    /// EN: Current Configurite schema version. Bumped when the schema changes.
    /// TR: Geçerli Configurite şema sürümü. Şema değiştiğinde artırılır.
    /// </summary>
    internal const int CurrentSchemaVersion = 3;

    private const string CreateConfigurationTable = """
        CREATE TABLE IF NOT EXISTS Configuration (
            Id          INTEGER PRIMARY KEY AUTOINCREMENT,
            Key         TEXT    NOT NULL,
            Value       TEXT    NOT NULL,
            IsEncrypted INTEGER NOT NULL DEFAULT 0,
            Environment TEXT,
            CreatedUtc  TEXT    NOT NULL DEFAULT (datetime('now')),
            UpdatedUtc  TEXT    NOT NULL DEFAULT (datetime('now')),
            UNIQUE(Key, Environment)
        );
        """;

    private const string CreateEnvironmentIndex =
        "CREATE INDEX IF NOT EXISTS IX_Configuration_Environment ON Configuration(Environment);";

    private const string CreateMetadataTable = """
        CREATE TABLE IF NOT EXISTS Metadata (
            Key   TEXT PRIMARY KEY,
            Value TEXT NOT NULL
        );
        """;

    // Schema v2 — the audit log. Idempotent CREATE so v1 databases
    // upgrade silently on the next EnsureSchema() call.
    // Şema v2 — denetim günlüğü. Idempotent CREATE; v1 veritabanları
    // bir sonraki EnsureSchema() çağrısında sessizce yükselir.
    private const string CreateAuditLogTable = """
        CREATE TABLE IF NOT EXISTS AuditLog (
            Id          INTEGER PRIMARY KEY AUTOINCREMENT,
            Operation   TEXT    NOT NULL,
            Key         TEXT,
            Environment TEXT,
            User        TEXT,
            Timestamp   TEXT    NOT NULL DEFAULT (datetime('now'))
        );
        """;

    private const string CreateAuditLogTimestampIndex =
        "CREATE INDEX IF NOT EXISTS IX_AuditLog_Timestamp ON AuditLog(Timestamp);";

    private const string GlobalKeyIndexName = "UX_Configuration_GlobalKey";

    // Schema v3 — SQL treats NULLs as distinct, so UNIQUE(Key, Environment) never stopped a global
    // key (Environment IS NULL) from being inserted again. Every global update left the old row, and
    // the old secret, behind. The highest Id is the last value written, so that row is the one kept.
    // Şema v3 — SQL'de NULL değerler birbirine eşit sayılmaz; bu yüzden UNIQUE(Key, Environment)
    // global bir anahtarın (Environment IS NULL) tekrar eklenmesini hiç engellemedi. Her global
    // güncelleme eski satırı, yani eski sırrı geride bıraktı. En yüksek Id son yazılan değerdir; o kalır.
    private const string DeleteStaleGlobalRows = """
        DELETE FROM Configuration
        WHERE Environment IS NULL
          AND Id NOT IN (SELECT MAX(Id) FROM Configuration WHERE Environment IS NULL GROUP BY Key);
        """;

    private const string CreateGlobalKeyIndex =
        $"CREATE UNIQUE INDEX {GlobalKeyIndexName} ON Configuration(Key) WHERE Environment IS NULL;";

    /// <summary>
    /// EN: Creates the schema on the supplied open connection inside a single transaction.
    /// TR: Verilen açık bağlantı üzerinde, tek bir işlem (transaction) içinde şemayı oluşturur.
    /// </summary>
    /// <param name="connection">
    /// EN: An open <see cref="SqliteConnection"/>.
    /// TR: Açık bir <see cref="SqliteConnection"/> nesnesi.
    /// </param>
    public static void Initialize(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var transaction = connection.BeginTransaction();

        Execute(connection, transaction, CreateConfigurationTable);
        Execute(connection, transaction, CreateEnvironmentIndex);
        Execute(connection, transaction, CreateMetadataTable);
        Execute(connection, transaction, CreateAuditLogTable);
        Execute(connection, transaction, CreateAuditLogTimestampIndex);

        // EN: Keyed on the index rather than SchemaVersion: older releases write "2" back on startup.
        // TR: SchemaVersion'a değil indekse bakılır: eski sürümler açılışta değeri "2"ye geri yazar.
        if (!IndexExists(connection, transaction, GlobalKeyIndexName))
        {
            Execute(connection, transaction, DeleteStaleGlobalRows);
            Execute(connection, transaction, CreateGlobalKeyIndex);
        }

        UpsertMetadata(connection, transaction, "SchemaVersion", CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture));

        transaction.Commit();
    }

    /// <summary>
    /// EN: Checks, without writing, whether <see cref="Initialize"/> would have nothing to do.
    /// TR: <see cref="Initialize"/> çağrısının yapacağı bir iş kalıp kalmadığına yazmadan bakar.
    /// </summary>
    public static bool IsCurrent(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT COUNT(*) FROM sqlite_master
            WHERE (type = 'table' AND name IN ('Configuration', 'Metadata', 'AuditLog'))
               OR (type = 'index' AND name IN ('IX_Configuration_Environment', 'IX_AuditLog_Timestamp', '{GlobalKeyIndexName}'));
            """;
        if (Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) != 6)
        {
            return false;
        }

        cmd.CommandText = "SELECT Value FROM Metadata WHERE Key = 'SchemaVersion';";
        return cmd.ExecuteScalar() as string == CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture);
    }

    private static bool IndexExists(SqliteConnection connection, SqliteTransaction transaction, string name)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'index' AND name = $name;";
        cmd.Parameters.AddWithValue("$name", name);
        return cmd.ExecuteScalar() is not null;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void UpsertMetadata(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string key,
        string value)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO Metadata (Key, Value) VALUES ($key, $value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }
}
