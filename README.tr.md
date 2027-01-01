![Configurite — Secure SQLite Config](assets/logo-400.png)

# Configurite

[English](README.md) | **Türkçe**

> ASP.NET Core / .NET 8+ için güvenli, şifrelenmiş SQLite tabanlı yapılandırma sağlayıcısı

[![CI](https://github.com/hacioguz/configurite/actions/workflows/ci.yml/badge.svg)](https://github.com/hacioguz/configurite/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![.NET 8 / 9 / 10 / 11](https://img.shields.io/badge/.NET-8%20%2F%209%20%2F%2010%20%2F%2011-512BD4)](https://dotnet.microsoft.com/)

Configurite, `appsettings.json` dosyasının yerini alır. Ayarlar tek bir SQLite dosyasında durur, içindeki sırlar şifrelidir; kodunuz onları yine `IConfiguration` üzerinden okur.

![Ayarlar JSON dosyalarından şifreli bir SQLite dosyasına taşınır; Configurite onları kodunuz için bellekte çözer](docs/images/overview.tr.svg)

*Ana anahtar veritabanına hiç yazılmaz. O olmadan şifreli değerler okunamaz.*

## Hızlı başlangıç

Kütüphaneyi ve komut satırı aracını kurun:

```bash
dotnet add package Configurite
dotnet tool install -g Configurite.Cli
```

Bir ana anahtar oluşturun. Güvenli bir yerde kopyası dursun; anahtar kaybolursa şifreli değerler de kaybolur.

```bash
mkdir -p ~/.configurite && openssl rand -base64 32 > ~/.configurite/master.key && chmod 600 ~/.configurite/master.key
```

`appsettings*.json` dosyalarınızı, sırları şifreleyerek veritabanına taşıyın:

```bash
configurite migrate ./appsettings.db . --encrypt "ConnectionStrings:*" --encrypt "*:Password" --encrypt "*:ApiKey"
```

Uygulamanız oradan okusun:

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

`builder.Configuration["ConnectionStrings:Default"]` artık çözülmüş değeri döndürür. Çalıştığını gördükten sonra sırları JSON dosyalarından silin.

Göreli bir `DatabasePath`, proje klasörüne değil derleme çıktısı klasörüne göre çözülür; örnekte tam yol bu yüzden veriliyor.

## Paketler

| Paket | Ne yapar |
|---|---|
| [Configurite](https://www.nuget.org/packages/Configurite/) | Yapılandırma sağlayıcısı |
| [Configurite.Cli](https://www.nuget.org/packages/Configurite.Cli/) | `configurite` komutu: taşıma, düzenleme, anahtar rotasyonu, dışa aktarma |
| [Configurite.AdminUI](https://www.nuget.org/packages/Configurite.AdminUI/) | ASP.NET Core için Türkçe ve İngilizce web yönetim paneli |
| [Configurite.Postgres](https://www.nuget.org/packages/Configurite.Postgres/) | Kendi yükleme kodunuz için PostgreSQL deposu. Sağlayıcı, CLI ve yönetim paneli şimdilik yalnız SQLite ile çalışır |

Sürümün ilk sayısı .NET sürümünüzdür:

| Projeniz | Sürüm |
|---|---|
| `net8.0` | `8.*` |
| `net9.0` | `9.*` |
| `net10.0` | `10.*` |
| `net11.0` | `11.*` |

.NET 8 ve .NET 9'un Microsoft desteği 10 Kasım 2026'da bitti; yeni projelere .NET 10 veya 11 ile başlayın.

> **8.0, 9.0 veya 10.0'dan mı yükseltiyorsunuz?** Eski sürümler 8.1, 9.1, 10.1, 11.1 ve sonrasının yazdığı değerleri okuyamaz. Önce [sürüm notlarına](docs/release-notes/v11.1.0.md) bakın.

## Özellikler

- **Şifreleme**: PBKDF2 ile türetilen anahtarla AES-256-GCM. Her değer yalnız kendi anahtarında ve ortamında çözülür.
- **Üzerine yazarak silme**: silinen ve değiştirilen değerlerin üzerine SQLite dosyasında sıfır yazılır. Yedeklerinizdeki kopyalar durur.
- **Hot reload**: kaydedilen değişiklik yeniden başlatmadan `IOptionsMonitor<T>`'ye ulaşır.
- **Okuma izni yeter**: uygulama ayarlarını salt okunur dosyadan ya da bağlamadan yükler, hot reload da çalışır. Yazma izni yalnız yönetim paneli için gerekir.
- **Ortamlar**: `Development`, `Production` ve diğerleri tek dosyada, alışıldık öncelik sırasıyla.
- **Anahtar rotasyonu**: bütün değerler tek işlemde yeniden şifrelenir.
- **Denetim günlüğü**: panelden yapılan değişiklikler ve panelde gösterilen her sır.
- **Günlük, iz ve metrikler**: `ILogger` ve OpenTelemetry.
- **Doğrulanabilir paketler**: her sürümde SBOM ve imzalı köken belgesi bulunur.

## Dokümanlar

- [Geliştirici kılavuzu](docs/tr/developer-guide.md), boş projeden canlı ortama
- [Dokümanlar](docs/tr/README.md)
- [Doküman sitesi](https://hacioguz.github.io/Configurite/), aranabilir, API referansıyla birlikte
- [Güvenlik politikası](SECURITY.tr.md) ve [katkı rehberi](CONTRIBUTING.tr.md)

## Lisans

MIT, bkz. [LICENSE](LICENSE)
