using System.Text;
using Configurite.Encryption;
using Configurite.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Configurite.Tests;

/// <summary>
/// EN: A value that is no longer in the table must not stay readable in the database file either.
/// TR: Tabloda artık olmayan bir değer, veritabanı dosyasında da okunur halde kalmamalı.
/// </summary>
public sealed class SecureDeleteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("configurite-secure-").FullName;

    private string DbPath => Path.Combine(_folder, "test.db");

    // EN: The long value spills into overflow pages, which SQLite frees separately.
    // TR: Uzun değer, SQLite'ın ayrıca boşalttığı taşma sayfalarına yayılır.
    public static TheoryData<string> Secrets => new() { "OLD-SECRET", string.Concat(Enumerable.Repeat("OLD-SECRET", 2000)) };

    [Theory]
    [MemberData(nameof(Secrets))]
    public void ReplacedValue_LeavesNoTrace(string secret)
    {
        var store = CreateStore();
        store.Upsert("Db:Password", secret, isEncrypted: false, environment: null);
        AssertInFile("OLD-SECRET", expected: true);

        store.Upsert("Db:Password", "new", isEncrypted: false, environment: null);

        AssertInFile("OLD-SECRET", expected: false);
    }

    [Theory]
    [MemberData(nameof(Secrets))]
    public void DeletedValue_LeavesNoTrace(string secret)
    {
        var store = CreateStore();
        store.Upsert("Db:Password", secret, isEncrypted: false, environment: "Production");
        AssertInFile("OLD-SECRET", expected: true);

        store.Delete("Db:Password", "Production");

        AssertInFile("OLD-SECRET", expected: false);
    }

    [Fact]
    public void Upgrade_LeavesNoTraceOfStaleRows()
    {
        CreateStore();
        Execute("""
            DROP INDEX UX_Configuration_GlobalKey;
            INSERT INTO Configuration (Key, Value) VALUES ('Db:Password', 'OLD-SECRET'), ('Db:Password', 'new');
            """);
        AssertInFile("OLD-SECRET", expected: true);

        new SqliteConfiguriteStore(DbPath).EnsureSchema();

        AssertInFile("OLD-SECRET", expected: false);
    }

    [Fact]
    public void Rotation_LeavesNoTraceOfOldCiphertext()
    {
        const string oldKey = "old-master-key-for-tests-1234567890";
        var store = CreateStore();
        string ciphertext;
        using (var encryptor = ConfiguriteEncryption.CreateEncryptor(store, oldKey))
        {
            ciphertext = encryptor.Encrypt("secret", "Db:Password", null);
        }
        store.Upsert("Db:Password", ciphertext, isEncrypted: true, environment: null);
        AssertInFile(ciphertext, expected: true);

        new ConfiguriteKeyRotator(DbPath).Rotate(oldKey, "new-master-key-for-tests-1234567890");

        AssertInFile(ciphertext, expected: false);
    }

    private SqliteConfiguriteStore CreateStore()
    {
        var store = new SqliteConfiguriteStore(DbPath);
        store.EnsureSchema();
        return store;
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void AssertInFile(string text, bool expected)
    {
        // EN: Closing the last connection merges -wal into the database and removes it.
        // TR: Son bağlantı kapanınca -wal veritabanına işlenir ve silinir.
        SqliteConnection.ClearAllPools();
        var found = Directory.GetFiles(_folder).Any(f => File.ReadAllBytes(f).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0);
        Assert.Equal(expected, found);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
