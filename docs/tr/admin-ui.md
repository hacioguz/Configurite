# Yönetim Paneli

Configurite veritabanları için tak-çalıştır web yönetim paneli. Anahtarları gözatın, değerleri düzenleyin (düz veya şifreli), denetim günlüğünü tarayıcıdan ayrılmadan inceleyin. Çift dilli (İngilizce / Türkçe), front-end framework dependency'si yok, ~110 KB nupkg.

## Kurulum

```bash
dotnet add package Configurite.AdminUI
```

## Bağlama

```csharp
using Configurite;
using Configurite.AdminUI;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");

builder.Configuration.AddConfigurite(dbPath);

builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath    = dbPath;
    opts.DefaultLanguage = "tr";   // veya "en"
    opts.EnableAuditLog  = true;
});

var app = builder.Build();

app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization("ConfiguriteAdmin");   // Auth politikasını SİZ yazarsınız

app.Run();
```

Hepsi bu. `/configurite-admin` adresine gidin.

## Sayfalar

| Yol | Amaç |
|---|---|
| `/configurite-admin/` | Panel — toplam satır, şifreli sayısı, ortamlar, şema sürümü, denetim sayısı. |
| `/configurite-admin/keys` | Gözat / ortama göre filtrele / ekle / düzenle / sil / şifreliyi göster. |
| `/configurite-admin/audit` | Ters kronolojik denetim günlüğü (son 200 girdi). |

Herhangi bir URL'ye `?lang=tr` (veya `?lang=en`) ekleyerek dili değiştirin. Tercih bir `configurite_lang` çerezinde tutulur.

## Denetim günlüğü

`EnableAuditLog = true` (varsayılan) iken, arayüz üzerinden yapılan her `Upsert` ve `Delete` SQLite `AuditLog` tablosuna kaydedilir. Şifreli bir değerin gösterilmesi `Reveal` olarak yazılır; kayıt yazılamazsa değer de gösterilmez. `User` sütunu `HttpContext.User.Identity.Name` değerini yakalar; bu nedenle auth pipeline'ınızın yönetim endpoint'lerinden **önce** çalıştığından emin olun.

Denetim günlüğünü programatik olarak da kullanabilirsiniz:

```csharp
IConfiguriteAuditLog audit = new SqliteConfiguriteAuditLog(dbPath);
audit.Record("CustomOp", "MyKey", "Production", "ci-bot");
foreach (var entry in audit.ReadRecent(50)) { /* … */ }
```

## Güvenlik notu

Yönetim arayüzü **varsayılan olarak kimlik doğrulamasız** — bunu kasıtlı olarak yaptık; kendi politikanızın arkasına yerleştirirsiniz. Önerilen desen:

```csharp
app.MapConfiguriteAdmin("/configurite-admin")
   .RequireAuthorization(policy => policy
       .RequireAuthenticatedUser()
       .RequireRole("Admin"));
```

İç/intranet uygulamaları için ağ düzeyi kısıtlama (VPN/IP allowlist arkasında) da kabul edilebilir.

UI, kullanıcı **Göster**'e tıklayana kadar şifreli değerleri görüntülemez. Reveal işlemi anahtar+env bilgisini URL'de geçirir; panelin sırları hiç göstermemesi gerekiyorsa paneli ana anahtarsız çalıştırın, şifreli satırlar gizli kalır. Değiştirilmiş ya da başka bir anahtardan kopyalanmış değer gösterilmez; panel onu doğrulayamadığını yazar.

### Siteler arası istek sahteciliği (CSRF)

Her form bir antiforgery belirteci taşır; geçerli belirteci olmayan yazma isteği `400` alır. ASP.NET Core antiforgery servisini `AddConfiguriteAdmin` kaydeder, uygulamanız bunu zaten yapılandırıyorsa sizin ayarlarınız geçerli olur. Bunun iki sonucu var:

- `/keys` ve `/keys/delete` adreslerine doğrudan POST atan betikler artık çalışmaz. Otomasyon için `configurite` CLI'ını ya da `SqliteConfiguriteStore`'u kullanın.
- Arayüzü birden çok örnek sunuyorsa [Data Protection anahtarlarını](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/overview) paylaşmaları gerekir; yoksa birinde açılan formu diğeri reddeder.

## Şema geçişi

`EnsureSchema()` ilk çalıştırmada veritabanını yükseltir:

| Sürüm | Ne zamandan beri | Değişiklik |
|---|---|---|
| 2 | 8.0.1 / 9.0.1 / 10.0.1 | `AuditLog` tablosunu ekler. Mevcut verilere dokunmaz. |
| 3 | 8.1 / 9.1 / 10.1 / 11.1 | Global anahtarlar için benzersiz indeks ekler ve **eski kopyaları siler**. |

Sürüm 3'ten önce, ortamı olmayan bir anahtarı güncellemek yeni satır ekliyor, eskisini de yerinde bırakıyordu. Yükseltme her anahtarın son yazılan değerini tutar, diğerlerini siler. Eski değerlere ihtiyacınız varsa önce yedek alın.

Aynı veritabanına yazan bütün uygulamaları ve CLI'ı birlikte yükseltin. Eski bir sürüm, sürüm 3 veritabanında var olan global bir anahtarı güncellemeye kalkarsa benzersizlik kısıtı hatası alır; okuma çalışmaya devam eder.
