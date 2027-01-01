using Configurite.Internal;
using Microsoft.Data.Sqlite;

namespace Configurite.Storage;

/// <summary>
/// EN: SQLite-backed implementation of <see cref="IConfiguriteStore"/>. Opens a fresh connection
///     per operation; safe to share across threads.
/// TR: <see cref="IConfiguriteStore"/>'un SQLite tabanlı uygulaması. Her operasyon için yeni
///     bağlantı açar; thread'ler arası güvenle paylaşılabilir.
/// </summary>
public sealed class SqliteConfiguriteStore : IConfiguriteStore
{
    // EN: SQLite primary result codes. / TR: SQLite temel sonuç kodları.
    private const int SqliteReadOnly = 8;
    private const int SqliteCantOpen = 14;

    private readonly string _connectionString;
    private readonly string _databasePath;

    /// <summary>
    /// EN: Creates a store targeting the given SQLite database file.
    /// TR: Verilen SQLite veritabanı dosyasını hedefleyen bir store oluşturur.
    /// </summary>
    public SqliteConfiguriteStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        _databasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    /// <inheritdoc />
    public void EnsureSchema()
    {
        using var connection = OpenConnection();

        // EN: Nothing is written when the schema is already in place, so an application that only
        //     reads doesn't need write access to the file.
        // TR: Şema yerindeyse hiçbir şey yazılmaz; böylece yalnız okuyan uygulamanın dosyaya yazma
        //     iznine ihtiyacı olmaz.
        var isCurrent = SchemaInitializer.IsCurrent(connection);
        if (isCurrent && IsWal(connection))
        {
            // EN: Belongs to the connection, not the file, so it's set here too; the pool reuses the connection.
            // TR: Dosyaya değil bağlantıya aittir, bu yüzden burada da ayarlanır; havuz bağlantıyı yeniden kullanır.
            SetSynchronousNormal(connection);
            return;
        }

        try
        {
            CreateOrUpgradeSchema(connection);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteReadOnly or SqliteCantOpen)
        {
            // EN: Only the journal mode differs; reading works the same without WAL.
            // TR: Yalnız günlük modu farklı; WAL olmadan da okuma aynı şekilde çalışır.
            if (isCurrent)
            {
                return;
            }

            throw new InvalidOperationException(
                $"The Configurite database '{_databasePath}' is read-only, and its schema is missing or from an older release. " +
                "Open it once with write access, for example with 'configurite list', then make it read-only again.",
                ex);
        }
    }

    private static void CreateOrUpgradeSchema(SqliteConnection connection)
    {
        // Apply persistent PRAGMAs once during schema setup. WAL mode survives across
        // connections (it's stored in the database file itself), so subsequent reads/writes
        // benefit without per-connection PRAGMA overhead.
        // Kalıcı PRAGMA'ları şema kurulumunda bir kez uygula. WAL modu bağlantılar arasında
        // kalır (veritabanı dosyasında saklanır), sonraki okumalar/yazmalar bağlantı başına
        // PRAGMA overhead'i olmadan yararlanır.
        ApplyPersistentPragmas(connection);
        SecureDelete.Enable(connection);
        SchemaInitializer.Initialize(connection);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, ConfigEntry> ReadAll(string? environment)
    {
        using var connection = OpenConnection();

        // Pre-size the dictionary with a generous starting capacity. Most app configs are
        // < 64 entries; resizes from 64 to higher are rare and cheap. Avoiding an extra
        // SELECT COUNT(*) round-trip is more important than perfect sizing.
        // Sözlüğü cömert bir başlangıç kapasitesiyle önceden boyutlandır. Çoğu uygulama
        // konfigürasyonu < 64 girdi; 64'ten üstüne resize nadir ve ucuzdur. Ekstra bir
        // SELECT COUNT(*) round-trip'inden kaçınmak, mükemmel boyutlandırmadan önemlidir.
        var result = new Dictionary<string, ConfigEntry>(capacity: 64, StringComparer.OrdinalIgnoreCase);

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Key, Value, IsEncrypted, Environment
            FROM Configuration
            WHERE Environment IS NULL OR Environment = $env
            ORDER BY (Environment IS NULL) DESC, Environment;
            """;
        cmd.Parameters.AddWithValue("$env", (object?)environment ?? DBNull.Value);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            // Globals come first per ORDER BY; environment-specific rows overwrite them.
            // Globaller önce gelir; ortama özgü satırlar globalleri ezer.
            result[reader.GetString(0)] = new ConfigEntry(
                reader.GetString(1),
                reader.GetInt64(2) != 0,
                reader.IsDBNull(3) ? null : reader.GetString(3));
        }

        return result;
    }

    /// <inheritdoc />
    public bool TryGet(string key, string? environment, out ConfigEntry entry)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = environment is null
            ? """
              SELECT Value, IsEncrypted, Environment FROM Configuration
              WHERE Key = $key AND Environment IS NULL LIMIT 1;
              """
            : """
              SELECT Value, IsEncrypted, Environment FROM Configuration
              WHERE Key = $key AND Environment = $env LIMIT 1;
              """;
        cmd.Parameters.AddWithValue("$key", key);
        if (environment is not null)
        {
            cmd.Parameters.AddWithValue("$env", environment);
        }

        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            entry = new ConfigEntry(
                reader.GetString(0),
                reader.GetInt64(1) != 0,
                reader.IsDBNull(2) ? null : reader.GetString(2));
            return true;
        }

        entry = default;
        return false;
    }

    /// <inheritdoc />
    public void Upsert(string key, string value, bool isEncrypted, string? environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);

        using var connection = OpenConnection();
        SecureDelete.Enable(connection);
        using var cmd = connection.CreateCommand();
        // EN: Global rows have Environment = NULL, which never conflicts on (Key, Environment);
        //     they are matched through the partial unique index instead.
        // TR: Global satırlarda Environment NULL'dır ve (Key, Environment) üzerinde hiç çakışmaz;
        //     bu yüzden kısmi benzersiz indeks üzerinden eşleştirilir.
        var conflictTarget = environment is null
            ? "(Key) WHERE Environment IS NULL"
            : "(Key, Environment)";
        cmd.CommandText = $"""
            INSERT INTO Configuration (Key, Value, IsEncrypted, Environment, CreatedUtc, UpdatedUtc)
            VALUES ($key, $value, $enc, $env, datetime('now'), datetime('now'))
            ON CONFLICT{conflictTarget} DO UPDATE SET
                Value = excluded.Value,
                IsEncrypted = excluded.IsEncrypted,
                UpdatedUtc = datetime('now');
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.Parameters.AddWithValue("$enc", isEncrypted ? 1 : 0);
        cmd.Parameters.AddWithValue("$env", (object?)environment ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public int Delete(string key, string? environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        using var connection = OpenConnection();
        SecureDelete.Enable(connection);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = environment is null
            ? "DELETE FROM Configuration WHERE Key = $key AND Environment IS NULL;"
            : "DELETE FROM Configuration WHERE Key = $key AND Environment = $env;";
        cmd.Parameters.AddWithValue("$key", key);
        if (environment is not null)
        {
            cmd.Parameters.AddWithValue("$env", environment);
        }
        return cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public string? ReadMetadata(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Metadata WHERE Key = $key;";
        cmd.Parameters.AddWithValue("$key", key);

        var result = cmd.ExecuteScalar();
        return result is null or DBNull ? null : (string)result;
    }

    /// <inheritdoc />
    public void WriteMetadata(string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);

        using var connection = OpenConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Metadata (Key, Value) VALUES ($key, $value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        try
        {
            return OpenAndProbe(_connectionString);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteReadOnly or SqliteCantOpen && File.Exists(_databasePath))
        {
            return OpenImmutable(ex);
        }
    }

    /// <summary>
    /// EN: Opens the database in a folder where SQLite can't create its <c>-wal</c> and <c>-shm</c> files.
    ///     An immutable connection doesn't need them, but it doesn't see what is in <c>-wal</c> either,
    ///     so a database with unmerged changes is refused instead of returning old values.
    ///     Not pooled: an immutable connection never notices that the file has changed.
    /// TR: SQLite'ın <c>-wal</c> ve <c>-shm</c> dosyalarını oluşturamadığı klasördeki veritabanını açar.
    ///     Immutable bağlantı bunlara ihtiyaç duymaz, ama <c>-wal</c> içindekini de görmez; bu yüzden
    ///     birleştirilmemiş değişiklik varsa eski değer döndürmek yerine reddedilir.
    ///     Havuza konmaz: immutable bağlantı dosyanın değiştiğini hiç fark etmez.
    /// </summary>
    private SqliteConnection OpenImmutable(SqliteException cause)
    {
        var fullPath = Path.GetFullPath(_databasePath);
        var wal = new FileInfo(fullPath + "-wal");
        if (wal.Exists && wal.Length > 0)
        {
            throw new InvalidOperationException(
                $"The Configurite database '{_databasePath}' is read-only, and its latest changes are still in the '-wal' file, " +
                "which can't be read without write access. Stop the program that writes to the database, or open it once with write access.",
                cause);
        }

        return OpenAndProbe(new SqliteConnectionStringBuilder
        {
            DataSource = new Uri(fullPath).AbsoluteUri + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
    }

    private static SqliteConnection OpenAndProbe(string connectionString)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();

            // EN: SQLite reports a file or folder it can't use on the first read, not on open.
            // TR: SQLite kullanamadığı dosya ya da klasörü açılışta değil, ilk okumada bildirir.
            using var probe = connection.CreateCommand();
            probe.CommandText = "PRAGMA schema_version;";
            probe.ExecuteScalar();
            return connection;
        }
        catch
        {
            // EN: SQLite silently opened it read-only. Back in the pool, it would keep refusing writes
            //     after access is granted.
            // TR: SQLite bunu sessizce salt okunur açtı. Havuza dönerse, izin verildikten sonra da
            //     yazmayı reddetmeyi sürdürürdü.
            SqliteConnection.ClearPool(connection);
            connection.Dispose();
            throw;
        }
    }

    private static bool IsWal(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        return string.Equals(cmd.ExecuteScalar() as string, "wal", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// EN: Applies SQLite PRAGMAs once during schema setup. <c>journal_mode=WAL</c> is persisted
    ///     into the database file itself, so it survives across connections.
    ///     <c>synchronous=NORMAL</c> is WAL-safe and ~3x faster on writes than FULL; it
    ///     lasts as long as the connection, which the pool keeps.
    /// TR: Şema kurulumunda SQLite PRAGMA'larını bir kez uygular. <c>journal_mode=WAL</c>
    ///     veritabanı dosyasında kalıcıdır; bağlantılar arası kalır.
    ///     <c>synchronous=NORMAL</c> WAL-güvenli ve FULL'dan ~3x hızlıdır; havuzun
    ///     tuttuğu bağlantı boyunca geçerlidir.
    /// </summary>
    private static void ApplyPersistentPragmas(SqliteConnection connection)
    {
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode=WAL;";
            cmd.ExecuteNonQuery();
        }

        SetSynchronousNormal(connection);
    }

    private static void SetSynchronousNormal(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA synchronous=NORMAL;";
        cmd.ExecuteNonQuery();
    }
}
