using Configurite;
using Configurite.Internal;
using Configurite.Storage;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Configurite.Tests;

public sealed class HotReloadTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"configurite-reload-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public void ReloadOnChange_WhenDisabled_DoesNotPickUpUpdates()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Greeting", "v1", isEncrypted: false, environment: null);

        var config = new ConfigurationBuilder()
            .AddConfigurite(opts =>
            {
                opts.DatabasePath = _dbPath;
                opts.ReloadOnChange = false;
            })
            .Build();

        config["Greeting"].Should().Be("v1");

        store.Upsert("Greeting", "v2", isEncrypted: false, environment: null);

        // Without reload-on-change, the in-memory snapshot stays at v1.
        // ReloadOnChange kapalıyken bellek içi anlık görüntü v1 olarak kalır.
        config["Greeting"].Should().Be("v1");
    }

    [Fact]
    public void ManualReload_PicksUpUpdates_AndFiresChangeToken()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Greeting", "v1", isEncrypted: false, environment: null);

        // Build a provider directly so we can drive its reload synchronously.
        // Provider'ı doğrudan kuruyoruz; böylece reload'ı senkron tetikleyebiliriz.
        using var provider = new SqliteConfigurationProvider(new ConfiguriteOptions
        {
            DatabasePath = _dbPath,
            ReloadOnChange = true,
        });
        provider.Load();

        // Hook the provider's change token into a flag.
        // Provider'ın değişim tokenini bir bayrağa bağla.
        var reloaded = false;
        ChangeToken.OnChange(provider.GetReloadToken, () => reloaded = true);

        store.Upsert("Greeting", "v2", isEncrypted: false, environment: null);
        provider.TriggerReloadForTesting();

        reloaded.Should().BeTrue("the change token must fire after a reload");

        provider.TryGet("Greeting", out var value).Should().BeTrue();
        value.Should().Be("v2");
    }

    [Fact]
    public async Task FileSystemWatcher_DetectsExternalWrite_WithinTimeout()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Greeting", "v1", isEncrypted: false, environment: null);

        using var provider = new SqliteConfigurationProvider(new ConfiguriteOptions
        {
            DatabasePath = _dbPath,
            ReloadOnChange = true,
        });
        provider.Load();

        var tcs = new TaskCompletionSource();
        ChangeToken.OnChange(provider.GetReloadToken, () => tcs.TrySetResult());

        // External writer modifies the file. The watcher debounces, then triggers.
        // Dış yazıcı dosyayı değiştirir. Watcher debounce edip tetikler.
        store.Upsert("Greeting", "v2", isEncrypted: false, environment: null);

        // Throws TimeoutException if the FileSystemWatcher stays silent for 5 seconds.
        // FileSystemWatcher 5 saniye içinde tetiklenmezse TimeoutException fırlatır.
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        provider.TryGet("Greeting", out var value).Should().BeTrue();
        value.Should().Be("v2");
    }

    [Fact]
    public async Task Writes_FromConnectionThatStaysOpen_AreDetected()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Greeting", "v1", isEncrypted: false, environment: null);

        // EN: Never closed during the test, which is what hides the change from macOS file events.
        //     Unpooled, so ClearAllPools cannot close it either.
        // TR: Test boyunca kapanmaz; macOS dosya olaylarından değişikliği gizleyen de budur.
        //     Havuz dışıdır, ClearAllPools da onu kapatamaz.
        using var writer = new SqliteConnection($"Data Source={_dbPath};Pooling=False");
        writer.Open();

        using var provider = new SqliteConfigurationProvider(new ConfiguriteOptions
        {
            DatabasePath = _dbPath,
            ReloadOnChange = true,
        });
        provider.Load();

        foreach (var expected in new[] { "v2", "v3" })
        {
            Execute(writer, $"UPDATE Configuration SET Value = '{expected}' WHERE Key = 'Greeting';");
            await WaitForValueAsync(provider, "Greeting", expected);
        }
    }

    [Fact]
    public async Task Watcher_ReportsOneChangeOnce_AndStaysQuietWhenIdle()
    {
        using var writer = new SqliteConnection($"Data Source={_dbPath};Pooling=False");
        writer.Open();
        Execute(writer, "PRAGMA journal_mode=WAL; CREATE TABLE T (V INTEGER);");

        var calls = 0;
        using var watcher = new SqliteFileWatcher(_dbPath, () => Interlocked.Increment(ref calls));

        // EN: Events for the file creation above may still arrive; let them pass.
        // TR: Yukarıdaki dosya oluşturmanın olayları gecikmeli gelebilir; geçmelerini bekle.
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        var before = Volatile.Read(ref calls);

        Execute(writer, "INSERT INTO T VALUES (1);");
        await Task.Delay(TimeSpan.FromSeconds(3.5));

        (Volatile.Read(ref calls) - before).Should().Be(1);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static async Task WaitForValueAsync(SqliteConfigurationProvider provider, string key, string expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        string? actual;
        while (!provider.TryGet(key, out actual) || actual != expected)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "'{0}' should have been reloaded, last value was '{1}'", expected, actual);
            await Task.Delay(50);
        }
    }

    [Fact]
    public void Provider_Dispose_StopsWatcher()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Greeting", "v1", isEncrypted: false, environment: null);

        var provider = new SqliteConfigurationProvider(new ConfiguriteOptions
        {
            DatabasePath = _dbPath,
            ReloadOnChange = true,
        });
        provider.Load();
        provider.Dispose();

        // After Dispose, manually triggering must be a no-op (no exceptions).
        // Dispose sonrası manuel tetikleme no-op olmalı (istisna yok).
        var act = () => provider.TriggerReloadForTesting();
        act.Should().NotThrow();
    }
}
