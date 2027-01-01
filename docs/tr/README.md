# Configurite — Türkçe Dokümantasyon

> ASP.NET Core / .NET 8+ için güvenli, şifrelenmiş SQLite tabanlı yapılandırma sağlayıcısı.

## Neden Configurite?

`appsettings.json` gizli verileri düz metin olarak taşır. Configurite onu şifrelenmiş bir SQLite dosyasıyla değiştirir, standart `IConfiguration` API'sini korur ve şunları ekler:

- Değer başına **AES-256-GCM** şifreleme (PBKDF2-HMAC-SHA256, 600 000 iterasyon); değer kendi anahtarına ve ortamına bağlıdır.
- **Üzerine yazarak silme**: silinen ve değiştirilen değerlerin üzerine dosyada sıfır yazılır.
- `FileSystemWatcher` ve `IChangeToken` ile **hot reload**.
- **Salt okunur çalışma**: yönetim paneli yoksa uygulamanın veritabanına yazma izni gerekmez.
- Tek dosyada **ortam-bilinçli** override'lar (`Development`, `Production`, …).
- Mevcut tüm `appsettings*.json` dosyalarından **tek seferlik geçiş**.

![Ayarlar JSON dosyalarından şifreli bir SQLite dosyasına taşınır; Configurite onları kodunuz için bellekte çözer](../images/overview.tr.svg)

*CLI ve yönetim paneli, uygulamanızla aynı veritabanını kullanır.*

## İçindekiler

1. [Başlangıç](getting-started.md)
2. [Geliştirici kılavuzu](developer-guide.md): boş projeden canlı ortama
3. [Şifreleme modeli](encryption.md)
4. [appsettings.json'dan geçiş](migration.md)
5. [Hot reload](hot-reload.md)
6. [Anahtar rotasyonu](key-rotation.md)
7. [CLI aracı](cli.md)
8. [Yönetim paneli](admin-ui.md)
9. [Performans](benchmarks.md)
10. [Güvenlik mimarisi](security.md)
11. [Gözlemlenebilirlik](observability.md)
12. [PostgreSQL arka ucu](postgres-backend.md)
13. [Sürümleme politikası](versioning.md)
14. [API referansı](api-reference.md)

## 30 saniyede başla

```csharp
using Configurite;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});
```

Göreli bir `DatabasePath`, proje klasörüne değil derleme çıktısı klasörüne göre çözülür; örnekte tam yol bu yüzden veriliyor.

Sonra dilediğin yerde:

```csharp
public sealed class HomeController(IConfiguration cfg) : Controller
{
    public string ApiKey => cfg["Auth:ApiKey"]!; // Load sırasında çözüldü
}
```

## Lisans

MIT — bkz. [LICENSE](../../LICENSE).
