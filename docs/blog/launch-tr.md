---
title: Configurite — ASP.NET Core için şifrelenmiş SQLite tabanlı yapılandırma
date: 2027-01-01
tags: [.NET, ASP.NET Core, yapılandırma, güvenlik, SQLite]
---

# Configurite ile Tanışın

> *`appsettings.json` için tak-çalıştır alternatif. AES-256-GCM şifreleme, hot reload, denetim günlüğü, web yönetim paneli ve dotnet tool — 4 paket tek koordineli sürüm olarak yayınlanıyor.*

Bir takım arkadaşının PR'ını açıp `appsettings.Production.json`'ın gerçek veritabanı parolaları taşıdığını gördüyseniz, bu yazı sizin için.

## `appsettings.json`'ın Sorunu

`appsettings.json` .NET'in fiili çalışma zamanı yapılandırması. Sırlar olmayan şeyler için (log level, feature flag, ayarlanabilir parametreler) harika; geri kalanı için tehlikeli:

- **Diskte düz metin.** Dosya okuma erişimi olan herkes (CI logları, konteyner imajları, yedek bantlar, kazara git push'ları) sırlarınızı görür.
- **Denetim yok.** Geçen Salı `ConnectionStrings:Default`'u kim değiştirdi? Bilen yok.
- **Ortam başına bir dosya.** Override semantiği net ama dosya çoğalması gerçek bir dert.
- **Düzenleme = redeploy.** Operasyon kılavuzları "appsettings.json'u düzenle ve pod'u yeniden başlat" diyor.

Cloud yanıtı "secrets manager kullan" — Vault, KMS, Key Vault. Çalışırlar. Aynı zamanda çalıştırmanız, güvende tutmanız, gözlemlemeniz ve para ödemeniz gereken başka bir altyapı parçası. Global sır omurgası ihtiyacı olmayan servisler için bu cevap aşırılıktır.

**Configurite ortadaki çözüm.** Tek bir SQLite dosyası `appsettings.json`'ın yerine geçer. Şifreli olarak işaretlediğiniz değerler AES-256-GCM + PBKDF2-HMAC-SHA256 anahtar türetimi ile korunur. Düz değerler düz kalır (`Logging:LogLevel:Default` şifrelenmek zorunda değil). Tüm bu standart `IConfiguration` API'sini, hot reload'u ve dotnet ekosistem rahatlığını korur.

## Yazdığınız Şey Şu

```csharp
using Configurite;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});

var app = builder.Build();
app.Run();
```

Hepsi bu. İlk çalıştırma şemayı oluşturur, sonraki her çalıştırma SQLite'tan yükler. `IConfiguration["ConnectionStrings:Default"]` çözülmüş bir string'i şeffaf olarak döndürür. `IOptionsMonitor<T>` standart hot reload pipeline'ı üzerinden dosya değişikliklerine tepki verir.

## Kutudan Çıkar Çıkmaz Ne Alıyorsunuz?

8.1 / 9.1 / 10.1 / 11.1 sürümü **dört NuGet paketini** lockstep yayınlıyor:

| Paket | Amaç | Boyut |
|---|---|---|
| `Configurite` | Yapılandırma sağlayıcı kütüphanesi. | 140 KB |
| `Configurite.Cli` | `configurite` komut satırı aracı — migrate, rotate, audit, export. | 27 MB |
| `Configurite.AdminUI` | ASP.NET Core uygulamalarına tak-çalıştır web yönetim paneli. | 110 KB |
| `Configurite.Postgres` | PostgreSQL ile desteklenen `IConfiguriteStore` uygulaması. | 100 KB |

Bir, iki veya dördünü birden kurarsınız. Birlikte sürümlenirler: `Configurite 9.x` kurarsanız `Configurite.AdminUI 9.x`'i kaynak-uyumlu bilerek alabilirsiniz.

## Geçiş: JSON yayınlamayı bırakın, veritabanı yayınlamaya başlayın

```bash
configurite migrate ./appsettings.db ./config-folder \
    --encrypt "ConnectionStrings:*" \
    --encrypt "*:Password" \
    --encrypt "*:ApiKey"
```

Bu tek komut:

1. `./config-folder` içindeki her `appsettings.json` ve `appsettings.{Env}.json`'ı okur.
2. Yuvalanmış anahtarları .NET yapılandırma sisteminin kullandığı `:`-ayrılı yollara düzleştirir.
3. Her dosya adından ortamı algılar (`.Production.json` → `Environment = "Production"`).
4. Düz değerleri doğrudan yazar; glob desenlerinden herhangi biriyle eşleşen değerleri şifreler.
5. Tek satırlık özet rapor verir: `migrated 2 file(s): 9 written, 2 encrypted, 0 skipped`.

Oluşan `appsettings.db` dosyasını Git'e koymayın. Ana anahtar olmadan şifreli değerleri çözmek pratikte mümkün değil (AES-256, 600 000 iterasyonlu PBKDF2, her veritabanına ayrı salt), ama şifrelemediğiniz her şey okunur ve eski kopyalar geçmişte kalır. `.gitignore` dosyasına `*.db` ekleyin, veritabanını koddan ayrı dağıtın.

Ters yönde dışa aktarıcı da var:

```bash
configurite export ./appsettings.db ./out --per-env --decrypt --master-key-file ./master.key
```

İstediğinizde JSON'a geri dönebilirsiniz. (Ya da config'inizin zaman içinde sürümlerini karşılaştırabilirsiniz; denetim günlüğü bunu daha da kolaylaştırıyor.)

## Şifreleme Hikayesi

Crypto katmanları ve neden her biri:

- **AES-256-GCM** veri şifresi olarak. Authenticated encryption — kurcalama okunduğunda hata fırlatır. NIST onaylı ve .NET'in kendi içinde (`AesGcm`).
- **Her değer kendi anahtarına ve ortamına bağlıdır.** Başka bir satıra, örneğin uygulamanızın ekrana yazdığı bir anahtara kopyalanan şifreli parola orada çözülmez.
- **PBKDF2-HMAC-SHA256** 600 000 iterasyonla anahtar türetimi; OWASP'ın SHA-256 için önerdiği sayı. Bu da .NET'in içinde. Argon2id'yi düşündük — GPU saldırılarına karşı modern kazanan, ama üçüncü parti crypto paketi eklemek güven yüzeyini büyütürdü ve config-sırrı kullanım durumu için cömert iterasyonlu PBKDF2 yeterli.
- **DB başına 32 byte salt**, `Metadata` tablosunda saklanır, ana anahtar yanına asla yazılmaz.
- **Şifreleme başına 12 byte nonce** `RandomNumberGenerator.GetBytes` ile. Aynı düz metin asla aynı şifreli metni üretmez.
- **Ana anahtar** fallback zincirinden çözümlenir: option → env var → `~/.configurite/master.key` anahtar dosyası. Veritabanında asla saklanmaz. Operasyonel hikâyeyi detaylı belgeliyoruz; kısaca: anahtarı veriyle aynı yere koymayın.

Veritabanında asla düz metin durmaması gereken anahtarları da belirtebilirsiniz. Biri şifreli bağlantı dizenizin yerine kendi sunucusunu gösteren bir değer koyarsa uygulama onu yüklemez:

```csharp
opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
```

Uygulamanın kendi ayarlarına yazma izni olması da gerekmiyor. Veritabanını salt okunur bağlayın; yükleme de hot reload da aynı şekilde çalışır, uygulamaya sızan biri ise ayarları değiştiremez. Yazma izni yalnız yönetim paneli için gerekir.

Eski değerler de dosyada kalmaz. SQLite normalde silinen satırın yerini yalnız boş olarak işaretler; geçen yılın parolası dosyadan hâlâ okunabilir. Configurite, silinen ve değiştirilen değerlerin üzerine sıfır yazdırır. Veritabanını kullanan son uygulama kapanana kadar `-wal` dosyasında bir kopya kalabilir, yedeklerinizdeki kopyalar da durur; bu yüzden sızan parolayı yine kaynağında değiştirin.

Tüm bu [docs/tr/security.md](https://github.com/hacioguz/configurite/blob/main/docs/tr/security.md)'de belgelendi — tehdit modeli, engelleyemediklerimiz dahil altı somut saldırı senaryosu ve üretim kontrol listesi.

## Gerçekten Çalışan Hot Reload

`ReloadOnChange = true` ve bitti:

```csharp
public sealed class GreetingService(IOptionsMonitor<GreetingOptions> opts)
{
    public string CurrentMessage => opts.CurrentValue.Message;
    public void StartListening() => opts.OnChange(o => Console.WriteLine($"yeni: {o.Message}"));
}
```

Altta:

1. Veritabanı klasörü üzerinde `FileSystemWatcher`, `.db` + `-journal` / `-wal` / `-shm` kardeşleri için filtreleme. İşletim sisteminin bildirmediği değişiklikler için saniyede bir ayrıca bakılır.
2. 250 ms debounce — tek bir SQLite commit'i birden çok dosya event'i fırlatır, hepsi tek reload'a birleştirilir.
3. Provider yeniden okur, çözer, `IChangeToken` üzerinden `OnReload()` sinyali verir. `IOptionsMonitor<T>` yayar.
4. Geri çağrımdaki başarısızlıklar (yazma sırasında geçici dosya kilidi) günlüğe yazılır; uygulama son geçerli değerleriyle devam eder, izleyici çalışmayı sürdürür.

Dört .NET sürümünde (8 / 9 / 10 / 11) Linux, macOS ve Windows'ta test edildi.

## Atomik Anahtar Rotasyonu

Yerleşik bir yardımcı sınıf, ana anahtarı tek adımda değiştirir:

```csharp
using var rotator = new ConfiguriteKeyRotator(dbPath);
var result = rotator.Rotate(oldKey, newKey);
Console.WriteLine($"{result.RowsRotated} satır yeni anahtar altında yeniden şifrelendi.");
```

Veya CLI'dan:

```bash
configurite rotate ./appsettings.db --old-file ./old.key --new-file ./new.key
```

Anahtarlar dosyadan okunur; işlem listesinde ve kabuk geçmişinde görünmez.

Tüm rotasyon tek bir SQLite transaction'da çalışır:

1. **Begin transaction** ve yazma kilidini al; bu sırada kimse bir şey değiştiremez.
2. Her `IsEncrypted = 1` satırı eski anahtarla bellekte çöz. Yeni salt üret, `Metadata`'ya yaz. Yeni encryptor kur. Her satırın ciphertext'ini değiştir.
3. **Commit.** Veya herhangi bir hatada tamamen geri al — veritabanı **eski** anahtarda kalır. Kısmi durum yoktur.

Çalışan uygulamalar yükledikleri değerlerle devam eder; yeni anahtarla yeniden başlatmanız gerekir.

Yanlış eski anahtar herhangi bir yazma yapılmadan **önce** `CryptographicException` fırlatır. Orijinal ciphertext'i byte-byte yakalayıp başarısız rotasyondan sonra dokunulmadığını doğrulayan testimiz var.

## Yönetim Paneli

Bazen bir değeri düzenlemeniz gerekir. Bazen ne olduğunu görmek istersiniz.

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath    = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.DefaultLanguage = "tr";   // veya "en"
});

app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization("ConfiguriteAdmin");
```

`/configurite-admin`'de üç sayfa:

- **Panel** — toplam satır, şifreli sayısı, ortamlar, şema sürümü, denetim sayısı.
- **Anahtarlar** — gözat, ortama göre filtrele, ekle, sil, şifreli değerleri talep üzerine göster.
- **Denetim günlüğü** — son 200 girdi, ters kronolojik, kim ne zaman ne değiştirdi.

Bağımlılıksız, sunucuda üretilen HTML — JS framework yok, Razor compilation yok, Blazor runtime yok. Bilerek minimal çünkü **auth size ait** (`RequireAuthorization`), ve admin UI karmaşıklığı üretimde ayağa basabilir. Her form antiforgery belirteci taşır; başka bir site onu tarayıcınız üzerinden gönderemez. Paneli barındıran uygulamanın veritabanına yazma izni olmalı.

Denetim günlüğü tablosu aynı SQLite veritabanında (`AuditLog`); panelden yapılan her değişiklik ve panelde gösterilen her şifreli değer buraya yazılır. CLI ile yapılan değişiklikler kaydedilmez. Programatik `IConfiguriteAuditLog` kendi kodunuzdan yazmanıza da izin verir.

## Gözlemlenebilirlik

Bir `ILogger` geçirin:

```csharp
opts.Logger = loggerFactory.CreateLogger("Configurite");
```

Beş `EventId`-tagged mesaj alırsınız: load tamamlandı, optional eksik, required eksik, reload tamamlandı, reload başarısız. Hepsi `LoggerMessage` source generator ile derlenmiş — seviye kapalıyken sıfır tahsis.

OpenTelemetry `ActivitySource` ve `Meter`'a abone olun:

```csharp
.WithTracing(t => t.AddSource(ConfiguriteTelemetry.SourceName))
.WithMetrics(m => m.AddMeter(ConfiguriteTelemetry.MeterName))
```

Activity'ler ve metrikler:

- `Configurite.Load` activity, `database`, `environment`, `rows.total`, `rows.decrypted` tag'leri ile.
- `configurite.loads.total`, `configurite.reloads.total`, `configurite.decryptions.total`, `configurite.watcher.errors.total` sayaçları.
- `configurite.load.duration` histogramı (p50/p99 hazır).

Standart .NET araçları, standart bağlama, sıfır özel telemetri pipeline'ı.

## Performans

Aşağıdaki sayılar BenchmarkDotNet `--job short` macOS / Apple Silicon'dan. Yeniden üretmek: `dotnet run --project benchmarks/Configurite.Benchmarks -c Release`.

| İşlem | Maliyet |
|---|---|
| AES-GCM encrypt 16 B | 2.0 µs |
| AES-GCM encrypt 4 KB | 4.2 µs |
| PBKDF2 türet (600 000 iterasyon) | 90 ms (süreç başına bir kez) |
| `TryGet` | 6.6 µs sabit |
| `Upsert` (WAL+synchronous=NORMAL sonrası) | 63 µs |
| Provider load 1 000 düz satır | ~470 µs |
| Provider load 1 000 satır, %50 şifreli | ~93 ms |

Manşet: şifreli sırları olan bir uygulama açılışta PBKDF2 için bir kez ~90 ms öder; sonrasında satır başına çözüm maliyeti ihmal edilebilir. Şifreleme kullanmayan bir uygulama 1 000 anahtar için yaklaşık yarım milisaniye öder. Configurite hiçbir zaman istek hot path'ında değildir.

## Anlamlı Sürümleme

Configurite **TFM-major sürümleme** kullanır — paket sürümünün major bileşeni .NET hedef framework'ünü yansıtır. Library, CLI, AdminUI ve Postgres **lockstep** yayınlanır.

| .NET | Paket hattı |
|---|---|
| `net8.0` | `Configurite 8.x.y` |
| `net9.0` | `Configurite 9.x.y` |
| `net10.0` | `Configurite 10.x.y` |
| `net11.0` | `Configurite 11.x.y` |

Floating aralıklarla bir hatta sabitleyin:

```xml
<PackageReference Include="Configurite" Version="10.*" />
```

.NET 11'e geçmek için `11.*` yazarsınız. Aradan **sürpriz major bump çıkmaz**. Her sürümde paket başına tek kaynak ağacından dört ayrı `.nupkg` çıkar — aynı kod, dört TFM, dört sürüm.

.NET 8 ve .NET 9'un Microsoft desteği Kasım 2026'da bitti. Bu hatları yayınlamaya devam ediyoruz, ama yeni projelere .NET 10 veya 11 ile başlayın.

## Doğrulayabileceğiniz Paketler

GitHub Release sayfasındaki her paketin bir SBOM'u ve onu hangi depo, commit ve iş akışının ürettiğini söyleyen imzalı bir belgesi var:

```bash
gh attestation verify Configurite.11.1.0.nupkg --repo hacioguz/Configurite
```

## Sıradaki

Henüz tarih yok, ama sırada yapmak istediklerimiz bunlar:

- **`AddConfigurite` ile istediğiniz depo**: provider, sabit SQLite deposu yerine herhangi bir `IConfiguriteStore` (Postgres, kendi arka ucunuz) kullanabilsin.
- **Değiştirilirse belli olan denetim günlüğü**: yalnız eklenebilen, hash zincirli. Bugünkü günlük aynı veritabanında duruyor ve yazma erişimi olan herkes onu düzenleyebilir.
- **Argon2id**: üçüncü parti kripto paketi gerektirmeden kullanabilirsek yeniden bakacağız.

Eksik gördüğünüz bir şey varsa issue açın.

## Deneyin

```bash
# Library
dotnet add package Configurite

# CLI tool
dotnet tool install -g Configurite.Cli

# Admin UI
dotnet add package Configurite.AdminUI

# PostgreSQL backend
dotnet add package Configurite.Postgres
```

Kaynak, tam çift dilli dokümantasyon (İngilizce + Türkçe) ve benchmark'lar repo'da. Site her main push'unda GitHub Pages'e otomatik yayınlanıyor.

## Neden?

Çünkü ayrı bir secrets manager *veya* repo'nuzdaki düz metin sırlar olmadan bir .NET servisi yayınlayabilmelisiniz. Çünkü `appsettings.json` problemin yanlış yarısını çözdü. Çünkü kripto zordur ve kolay varsayılan değilse insanlar yanlış primitif (veya hiç) seçer.

Configurite istediğimiz kolay varsayılandı. Umarız sizin için de kolay varsayılandır.

— *Configurite katkıda bulunanları, 2027-01-01*
