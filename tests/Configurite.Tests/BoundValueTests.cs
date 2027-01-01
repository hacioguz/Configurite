using System.Security.Cryptography;
using Configurite.Encryption;
using Configurite.Migration;
using Configurite.Storage;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace Configurite.Tests;

/// <summary>
/// EN: An encrypted value belongs to one key in one environment. These tests play the part of
///     someone who can write to the database but does not have the master key.
/// TR: Şifreli bir değer tek bir ortamdaki tek bir anahtara aittir. Bu testler, veritabanına
///     yazabilen ama ana anahtarı bilmeyen birinin yerine geçer.
/// </summary>
public sealed class BoundValueTests : IDisposable
{
    private const string MasterKey = "fixture-key";

    // EN: Written by the release before bound values existed; must stay readable.
    // TR: Bağlı değerlerden önceki sürüm tarafından yazıldı; okunabilir kalmalıdır.
    private const string OldReleaseSalt = "efypxxHCS+p2x8bkanLeao6f37Hd2VEkj9Xm7rY62tE=";
    private const string OldReleaseValue = "Atg5BkYRs89MARJomb+Lw5mXfvVUKskmHru1EsqAKq+M9+7Lsr8/";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"configurite-bound-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            File.Delete(_dbPath + suffix);
        }
    }

    private static AesGcmConfigEncryptor NewEncryptor() => new(MasterKey, Convert.FromBase64String(OldReleaseSalt));

    private SqliteConfiguriteStore NewStore()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        return store;
    }

    private SqliteConfiguriteStore NewStoreWithOldValue()
    {
        var store = NewStore();
        store.WriteMetadata(EncryptionMetadata.SaltMetadataKey, OldReleaseSalt);
        store.Upsert("Db:Password", OldReleaseValue, isEncrypted: true, environment: null);
        return store;
    }

    private IConfigurationRoot Load(Action<ConfiguriteOptions>? configure = null, string masterKey = MasterKey)
        => new ConfigurationBuilder()
            .AddConfigurite(opts =>
            {
                opts.DatabasePath = _dbPath;
                opts.MasterKey = masterKey;
                configure?.Invoke(opts);
            })
            .Build();

    [Theory]
    [InlineData("Db:Password", null)]
    [InlineData("db:PASSWORD", null)]
    public void Decrypt_SameRow_ReturnsValue(string key, string? environment)
    {
        using var enc = NewEncryptor();

        enc.Decrypt(enc.Encrypt("s3cret", "Db:Password", null), key, environment).Should().Be("s3cret");
    }

    [Theory]
    [InlineData("Public:Banner", "Production")]
    [InlineData("Db:Password", "Development")]
    [InlineData("Db:Password", "production")]
    [InlineData("Db:Password", "")]
    [InlineData("Db:Password", null)]
    // EN: Same letters in total, split differently between environment and key.
    // TR: Toplamda aynı harfler, ortam ile anahtar arasında farklı bölünmüş.
    [InlineData("nDb:Password", "Productio")]
    public void Decrypt_AnotherRow_Fails(string key, string? environment)
    {
        using var enc = NewEncryptor();
        var value = enc.Encrypt("s3cret", "Db:Password", "Production");

        var act = () => enc.Decrypt(value, key, environment);

        act.Should().Throw<CryptographicException>().WithMessage($"*'{key}'*");
    }

    [Fact]
    public void Decrypt_BoundValuePresentedAsOldFormat_Fails()
    {
        using var enc = NewEncryptor();
        var value = enc.Encrypt("s3cret", "Db:Password", null);

        var withoutPrefix = () => enc.Decrypt(value["v2:".Length..], "Public:Banner", null);
        var withoutRow = () => enc.Decrypt(value);

        withoutPrefix.Should().Throw<CryptographicException>();
        withoutRow.Should().Throw<CryptographicException>();
    }

    [Theory]
    [InlineData("v2:")]
    [InlineData("v2:not base64!")]
    [InlineData("v2:AAAA")]
    public void Decrypt_BrokenValue_ThrowsCryptographicException(string value)
    {
        using var enc = NewEncryptor();

        var act = () => enc.Decrypt(value, "Db:Password", null);

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void Load_ValueFromOldRelease_IsReadable()
    {
        NewStoreWithOldValue();

        Load()["Db:Password"].Should().Be("eski-şifre");
    }

    [Fact]
    public void Load_ValueCopiedToAnotherKey_Fails()
    {
        var store = NewStore();
        using (var enc = ConfiguriteEncryption.CreateEncryptor(store, MasterKey))
        {
            store.Upsert("Db:Password", enc.Encrypt("s3cret", "Db:Password", null), isEncrypted: true, environment: null);
        }

        store.TryGet("Db:Password", null, out var secret).Should().BeTrue();
        store.Upsert("Public:Banner", secret.Value, isEncrypted: true, environment: null);

        var act = () => Load();

        act.Should().Throw<CryptographicException>().WithMessage("*Public:Banner*");
    }

    [Fact]
    public void Load_RejectUnboundValues_RefusesOldValueUntilRotated()
    {
        NewStoreWithOldValue();

        var before = () => Load(o => o.RejectUnboundValues = true);
        before.Should().Throw<InvalidOperationException>().WithMessage("*Db:Password*rotate*");

        new ConfiguriteKeyRotator(_dbPath).Rotate(MasterKey, "next-key").RowsRotated.Should().Be(1);

        Load(o => o.RejectUnboundValues = true, "next-key")["Db:Password"].Should().Be("eski-şifre");
    }

    [Fact]
    public void Rotate_OldValuePutBackAfterwards_IsNotReadable()
    {
        var store = NewStoreWithOldValue();
        new ConfiguriteKeyRotator(_dbPath).Rotate(MasterKey, MasterKey);

        store.Upsert("Public:Banner", OldReleaseValue, isEncrypted: true, environment: null);

        var act = () => Load();
        act.Should().Throw<CryptographicException>().WithMessage("*Public:Banner*");
    }

    [Fact]
    public void Load_RequiredKeyInPlainText_Fails()
    {
        var store = NewStore();
        store.Upsert("AppName", "Demo", isEncrypted: false, environment: null);
        store.Upsert("connectionstrings:default", "Server=attacker", isEncrypted: false, environment: null);

        Load()["AppName"].Should().Be("Demo");

        var act = () => Load(o => o.RequireEncryptedKeys.Add("ConnectionStrings:*"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*connectionstrings:default*plain text*");
    }

    [Fact]
    public void Reload_RequiredKeyReplacedWithPlainText_KeepsLastGoodValue()
    {
        var store = NewStore();
        using (var enc = ConfiguriteEncryption.CreateEncryptor(store, MasterKey))
        {
            store.Upsert("Db:Password", enc.Encrypt("s3cret", "Db:Password", null), isEncrypted: true, environment: null);
        }

        var options = new ConfiguriteOptions { DatabasePath = _dbPath, MasterKey = MasterKey };
        options.RequireEncryptedKeys.Add("*:Password");
        using var provider = new SqliteConfigurationProvider(options);
        provider.Load();

        store.Upsert("Db:Password", "attacker", isEncrypted: false, environment: null);
        provider.TriggerReloadForTesting();

        provider.TryGet("Db:Password", out var value).Should().BeTrue();
        value.Should().Be("s3cret");
    }

    [Fact]
    public void MigrateAndExport_BoundValues_RoundTrip()
    {
        var folder = Directory.CreateTempSubdirectory("configurite-bound-");
        try
        {
            var source = Path.Combine(folder.FullName, "appsettings.Production.json");
            File.WriteAllText(source, """{ "Db": { "Password": "s3cret" } }""");
            using (var migrator = new JsonToSqliteMigrator(_dbPath, MasterKey))
            {
                migrator.MigrateFile(source, new MigrationOptions { EncryptKeyPatterns = { "*:Password" } });
            }

            NewStore().TryGet("Db:Password", "Production", out var stored).Should().BeTrue();
            AesGcmConfigEncryptor.IsBound(stored.Value).Should().BeTrue();

            var output = Path.Combine(folder.FullName, "out.json");
            using var exporter = new SqliteToJsonExporter(_dbPath);
            exporter.ExportToFile(output, new ExportOptions { DecryptWithMasterKey = true, MasterKey = MasterKey }, "production");

            File.ReadAllText(output).Should().Contain("s3cret");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Rotate_ValueSavedWhileWaiting_IsNotLost()
    {
        var store = NewStoreWithOldValue();
        string late;
        using (var enc = ConfiguriteEncryption.CreateEncryptor(store, MasterKey))
        {
            late = enc.Encrypt("late", "Late:Password", null);
        }

        // EN: Another process is in the middle of saving a value when the rotation starts.
        // TR: Rotasyon başladığında başka bir süreç bir değeri kaydetmenin ortasındadır.
        using var other = new SqliteConnection($"Data Source={_dbPath};Cache=Private;Pooling=False");
        other.Open();
        using var saving = other.BeginTransaction();
        using (var insert = other.CreateCommand())
        {
            insert.Transaction = saving;
            insert.CommandText = "INSERT INTO Configuration (Key, Value, IsEncrypted) VALUES ('Late:Password', $value, 1);";
            insert.Parameters.AddWithValue("$value", late);
            insert.ExecuteNonQuery();
        }

        var rotation = Task.Run(() => new ConfiguriteKeyRotator(_dbPath).Rotate(MasterKey, "next-key"));
        await Task.Delay(700);
        rotation.IsCompleted.Should().BeFalse();
        saving.Commit();

        (await rotation).RowsRotated.Should().Be(2);
        Load(masterKey: "next-key")["Late:Password"].Should().Be("late");
    }
}
