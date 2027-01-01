using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Configurite.AdminUI;
using Configurite.Audit;
using Configurite.Storage;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Configurite.Tests;

[Collection("Environment")]
public sealed class AdminUITests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"configurite-admin-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private IHost BuildHost(string? masterKey = null)
    {
        return new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(svc =>
                {
                    svc.AddRouting();
                    svc.AddHttpContextAccessor();
                    // EN: Keep the token keys in memory; the default writes them to the user's home folder.
                    // TR: Belirteç anahtarları bellekte kalsın; varsayılan, kullanıcının ev klasörüne yazar.
                    svc.AddDataProtection().UseEphemeralDataProtectionProvider();
                    svc.AddConfiguriteAdmin(opts =>
                    {
                        opts.DatabasePath = _dbPath;
                        opts.MasterKey = masterKey; // bypass env var entirely
                    });
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(e => e.MapConfiguriteAdmin("/admin"));
                });
            })
            .Start();
    }

    // EN: Does what the browser does: open the keys page, then post its token and cookie back.
    // TR: Tarayıcının yaptığını yapar: anahtarlar sayfasını açar, belirteç ve çerezi geri gönderir.
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        using var page = await client.GetAsync(new Uri("/admin/keys", UriKind.Relative));
        var html = await page.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        token.Should().NotBeEmpty();

        using var request = BuildPost(path, [.. fields, ("__RequestVerificationToken", WebUtility.HtmlDecode(token))]);
        request.Headers.Add("Cookie", page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        return await client.SendAsync(request);
    }

    private static HttpRequestMessage BuildPost(string path, params (string Name, string Value)[] fields)
        => new(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))),
        };

    [Theory]
    [InlineData("/admin/keys")]
    [InlineData("/admin/keys/delete")]
    public async Task Post_WithoutToken_IsRejected_AndChangesNothing(string path)
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("Target", "original", false, null);

        using var host = BuildHost();
        var client = host.GetTestClient();

        using var request = BuildPost(path, ("key", "Target"), ("value", "forged"), ("env", ""));
        var resp = await client.SendAsync(request);

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        store.TryGet("Target", null, out var entry).Should().BeTrue();
        entry.Value.Should().Be("original");
        new SqliteConfiguriteAuditLog(_dbPath).Count().Should().Be(0);
    }

    [Fact]
    public async Task Post_WithTokenButNoCookie_IsRejected()
    {
        using var host = BuildHost();
        var client = host.GetTestClient();
        var html = await client.GetStringAsync(new Uri("/admin/keys", UriKind.Relative));
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;

        using var request = BuildPost("/admin/keys", ("key", "X"), ("value", "y"), ("__RequestVerificationToken", token));
        var resp = await client.SendAsync(request);

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task KeysPage_IsNotCached()
    {
        using var host = BuildHost();
        using var resp = await host.GetTestClient().GetAsync(new Uri("/admin/keys", UriKind.Relative));

        resp.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task Dashboard_ReturnsHtmlWithStats()
    {
        // Seed some rows.
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("AppName", "Demo", false, null);
        store.Upsert("Greeting", "dev", false, "Development");

        using var host = BuildHost();
        var client = host.GetTestClient();

        var resp = await client.GetAsync(new Uri("/admin/", UriKind.Relative));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("text/html");

        var body = await resp.Content.ReadAsStringAsync();
        body.Should().Contain("Total rows");      // default lang = en
        body.Should().Contain("Encrypted");
        body.Should().Contain(">2<");             // 2 rows seeded
    }

    /// <summary>
    /// EN: The same setting has to mean the same file for the application and the panel.
    /// TR: Aynı ayar, uygulama ve panel için aynı dosyayı göstermeli.
    /// </summary>
    [Theory]
    [InlineData("appsettings.db")]
    [InlineData("data/settings.db")]
    [InlineData("/var/lib/app/settings.db")]
    public void DatabasePath_ResolvesLikeTheProvider(string path)
    {
        using var services = new ServiceCollection()
            .AddConfiguriteAdmin(opts => opts.DatabasePath = path)
            .BuildServiceProvider();

        var panel = services.GetRequiredService<IOptions<AdminUIOptions>>().Value.DatabasePath;

        panel.Should().Be(new ConfiguriteOptions { DatabasePath = path }.ResolveDatabasePath());
        Path.IsPathRooted(panel).Should().BeTrue();
    }

    /// <summary>
    /// EN: The footer names the installed package, without the commit hash.
    /// TR: Altlık kurulu paketin sürümünü gösterir; commit özeti görünmez.
    /// </summary>
    [Fact]
    public async Task Footer_ShowsPackageVersion()
    {
        var version = System.Diagnostics.FileVersionInfo
            .GetVersionInfo(typeof(AdminUIOptions).Assembly.Location).ProductVersion!.Split('+')[0];
        using var host = BuildHost();

        var body = await host.GetTestClient().GetStringAsync(new Uri("/admin/", UriKind.Relative));

        body.Should().Contain($"<footer>Configurite Admin · v{version}</footer>");
    }

    [Fact]
    public async Task LangQuery_SwitchesToTurkish()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();

        using var host = BuildHost();
        var client = host.GetTestClient();

        var body = await client.GetStringAsync(new Uri("/admin/?lang=tr", UriKind.Relative));
        body.Should().Contain("Toplam sat");      // "Toplam satır" — Turkish
    }

    [Fact]
    public async Task UpsertViaPost_CreatesRow_AndAuditLogsIt()
    {
        using var host = BuildHost();
        var client = host.GetTestClient();

        using var resp = await PostFormAsync(client, "/admin/keys", ("key", "FromUI"), ("value", "v1"), ("env", ""));
        resp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var store = new SqliteConfiguriteStore(_dbPath);
        store.TryGet("FromUI", null, out var entry).Should().BeTrue();
        entry.Value.Should().Be("v1");

        var audit = new SqliteConfiguriteAuditLog(_dbPath);
        audit.Count().Should().Be(1);
        audit.ReadRecent(1)[0].Operation.Should().Be("Upsert");
    }

    [Fact]
    public async Task DeleteViaPost_RemovesRow_AndAuditLogsIt()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        store.Upsert("DeleteMe", "x", false, null);

        using var host = BuildHost();
        var client = host.GetTestClient();

        using var resp = await PostFormAsync(client, "/admin/keys/delete", ("key", "DeleteMe"), ("env", ""));
        resp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        store.TryGet("DeleteMe", null, out _).Should().BeFalse();

        var audit = new SqliteConfiguriteAuditLog(_dbPath);
        audit.Count().Should().Be(1);
        audit.ReadRecent(1)[0].Operation.Should().Be("Delete");
    }

    [Fact]
    public async Task AuditPage_ListsRecentEntries()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        var audit = new SqliteConfiguriteAuditLog(_dbPath);
        audit.Record("Upsert", "Foo", null, "alice");

        using var host = BuildHost();
        var client = host.GetTestClient();

        var body = await client.GetStringAsync(new Uri("/admin/audit", UriKind.Relative));
        body.Should().Contain("Upsert");
        body.Should().Contain("Foo");
        body.Should().Contain("alice");
    }

    [Fact]
    public async Task EncryptedFlow_RoundTripsThroughUI()
    {
        // Use AdminUIOptions.MasterKey directly so env var races (parallel test classes) cannot
        // corrupt this assertion.
        // Paralel test sınıflarındaki env var race'lerini bypass etmek için MasterKey'i doğrudan opt'a geç.
        using var host = BuildHost(masterKey: "ui-test-key");
        var client = host.GetTestClient();

        using var resp = await PostFormAsync(
            client, "/admin/keys", ("key", "Secret"), ("value", "shh"), ("env", ""), ("encrypt", "1"));
        resp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        var hidden = await client.GetStringAsync(new Uri("/admin/keys", UriKind.Relative));
        hidden.Should().Contain("(encrypted)");
        hidden.Should().NotContain(">shh<");

        var revealed = await client.GetStringAsync(new Uri("/admin/keys?reveal=Secret&revealEnv=", UriKind.Relative));
        revealed.Should().Contain(">shh<");

        // EN: One entry for the save, one for the reveal; listing the page hidden adds none.
        // TR: Biri kayıt, biri gösterme için iki girdi; sayfayı gizli haliyle açmak girdi eklemez.
        var entries = new SqliteConfiguriteAuditLog(_dbPath).ReadRecent(10);
        entries.Select(e => e.Operation).Should().Equal("Reveal", "Upsert");
        entries[0].Key.Should().Be("Secret");
    }

    [Fact]
    public async Task Reveal_ValueCopiedFromAnotherKey_IsNotShown()
    {
        var store = new SqliteConfiguriteStore(_dbPath);
        store.EnsureSchema();
        using (var enc = Configurite.Encryption.ConfiguriteEncryption.CreateEncryptor(store, "panel-key"))
        {
            store.Upsert("Public:Banner", enc.Encrypt("top-secret", "Db:Password", null), isEncrypted: true, environment: null);
        }

        using var host = BuildHost("panel-key");
        var response = await host.GetTestClient().GetAsync("/admin/keys?reveal=Public:Banner&revealEnv=");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().NotContain("top-secret").And.Contain("cannot be verified");
    }
}
