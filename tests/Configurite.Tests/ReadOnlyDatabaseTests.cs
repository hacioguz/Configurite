using Configurite.Encryption;
using Configurite.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Configurite.Tests;

/// <summary>
/// EN: The application must load its settings without write access to the database.
/// TR: Uygulama, veritabanına yazma izni olmadan ayarlarını yükleyebilmeli.
/// </summary>
public sealed class ReadOnlyDatabaseTests : IDisposable
{
    private const string Key = "read-only-test-master-key-1234567890";
    private const UnixFileMode Write = UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    private readonly string _folder = Directory.CreateTempSubdirectory("configurite #1 %20-").FullName;

    private string DbPath => Path.Combine(_folder, "test.db");

    // EN: Windows has no Unix modes, and root ignores them. / TR: Windows'ta Unix izinleri yoktur, root ise onlara uymaz.
    private static bool CanRestrict => !OperatingSystem.IsWindows() && Environment.UserName != "root";

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Load_Works_WithoutWriteAccess(bool fileReadOnly, bool folderReadOnly)
    {
        if (!CanRestrict)
        {
            return;
        }

        CreateDatabase();
        Restrict(fileReadOnly, folderReadOnly);

        using var config = (ConfigurationRoot)Load();

        Assert.Equal("localhost", config["Mail:Host"]);
        Assert.Equal("secret", config["Mail:Password"]);
    }

    [Fact]
    public void ReadOnlyFolder_SeesAChangedFile()
    {
        if (!CanRestrict)
        {
            return;
        }

        CreateDatabase();
        Restrict(file: true, folder: true);
        var reader = new SqliteConfiguriteStore(DbPath);
        Assert.Equal("localhost", reader.ReadAll(null)["Mail:Host"].Value);

        Unrestrict();
        new SqliteConfiguriteStore(DbPath).Upsert("Mail:Host", "changed", isEncrypted: false, environment: null);
        SqliteConnection.ClearAllPools();
        Restrict(file: true, folder: true);

        Assert.Equal("changed", reader.ReadAll(null)["Mail:Host"].Value);
    }

    [Fact]
    public void ReadOnlyFolder_NeverReturnsValuesOlderThanTheWal()
    {
        if (!CanRestrict)
        {
            return;
        }

        CreateDatabase();

        // EN: A copy taken while the writer is open: the change is only in the -wal file.
        // TR: Yazan taraf açıkken alınan kopya: değişiklik yalnız -wal dosyasında.
        var copy = Path.Combine(_folder, "copy");
        Directory.CreateDirectory(copy);
        new SqliteConfiguriteStore(DbPath).Upsert("Mail:Host", "changed", isEncrypted: false, environment: null);
        File.Copy(DbPath, Path.Combine(copy, "test.db"));
        File.Copy(DbPath + "-wal", Path.Combine(copy, "test.db-wal"));
        Assert.True(new FileInfo(Path.Combine(copy, "test.db-wal")).Length > 0);
        SetWritable(copy, writable: false);

        try
        {
            string? value = null;
            var error = Record.Exception(() => value = new SqliteConfiguriteStore(Path.Combine(copy, "test.db")).ReadAll(null)["Mail:Host"].Value);

            Assert.True(value == "changed" || error is InvalidOperationException, $"value: {value}, error: {error}");
        }
        finally
        {
            SetWritable(copy, writable: true);
        }
    }

    [Fact]
    public void OldSchema_ReadOnly_ExplainsWhatToDo()
    {
        if (!CanRestrict)
        {
            return;
        }

        CreateDatabase();
        new SqliteConfiguriteStore(DbPath).WriteMetadata("SchemaVersion", "2");
        SqliteConnection.ClearAllPools();
        Restrict(file: true, folder: true);

        var error = Assert.Throws<InvalidOperationException>(() => new SqliteConfiguriteStore(DbPath).EnsureSchema());

        Assert.Contains("read-only", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureSchema_DoesNotWrite_WhenCurrent()
    {
        CreateDatabase();
        var before = File.ReadAllBytes(DbPath);

        new SqliteConfiguriteStore(DbPath).EnsureSchema();
        SqliteConnection.ClearAllPools();

        Assert.Equal(before, File.ReadAllBytes(DbPath));
    }

    private void CreateDatabase()
    {
        var store = new SqliteConfiguriteStore(DbPath);
        store.EnsureSchema();
        store.Upsert("Mail:Host", "localhost", isEncrypted: false, environment: null);
        using (var encryptor = ConfiguriteEncryption.CreateEncryptor(store, Key))
        {
            store.Upsert("Mail:Password", encryptor.Encrypt("secret", "Mail:Password", null), isEncrypted: true, environment: null);
        }
        SqliteConnection.ClearAllPools();
    }

    private IConfigurationRoot Load() => new ConfigurationBuilder()
        .AddConfigurite(opts =>
        {
            opts.DatabasePath = DbPath;
            opts.MasterKey = Key;
        })
        .Build();

    private void Restrict(bool file, bool folder)
    {
        if (file)
        {
            SetWritable(DbPath, writable: false);
        }
        if (folder)
        {
            SetWritable(_folder, writable: false);
        }
    }

    private void Unrestrict()
    {
        SetWritable(_folder, writable: true);
        SetWritable(DbPath, writable: true);
    }

    private static void SetWritable(string path, bool writable)
    {
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path) & ~Write;
            File.SetUnixFileMode(path, writable ? mode | UnixFileMode.UserWrite : mode);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Unrestrict();
        Directory.Delete(_folder, recursive: true);
    }
}
