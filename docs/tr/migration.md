# `appsettings.json`'dan geçiş

## Tek seferlik geçiş

```csharp
using Configurite.Migration;

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");

using var migrator = new JsonToSqliteMigrator(dbPath);

var result = migrator.MigrateDirectory(
    builder.Environment.ContentRootPath,
    baseFileName: "appsettings",
    options: new MigrationOptions
    {
        EncryptKeyPatterns =
        {
            "ConnectionStrings:*",
            "*:Password",
            "*:ApiKey",
        },
    });

Console.WriteLine($"{result.FilesProcessed} dosya / {result.KeysWritten} anahtar / {result.KeysEncrypted} şifreli");
```

## Dosya adı kuralları

![Üç appsettings dosyası satırlara dönüşür; ortam dosya adından gelir, desene uyan anahtarlar şifrelenir](../images/migration.tr.svg)

*Ortamı dosya adı, şifrelemeyi desenler belirler.*

| Dosya | Environment sütunu |
|---|---|
| `appsettings.json` | `NULL` (global) |
| `appsettings.Development.json` | `Development` |
| `appsettings.Production.json` | `Production` |
| `appsettings.Anything.json` | `Anything` |

`MigrationOptions.EnvironmentOverride` ile geçersiz kılınabilir.

## JSON nasıl satıra dönüşür?

| JSON | SQLite anahtarı | Değer |
|---|---|---|
| `"AppName": "Demo"` | `AppName` | `Demo` |
| `"Logging": { "LogLevel": { "Default": "Info" } }` | `Logging:LogLevel:Default` | `Info` |
| `"Hosts": [ "a.local", "b.local" ]` | `Hosts:0`, `Hosts:1` | `a.local`, `b.local` |
| `"Forecast": { "Days": 7, "Enabled": true }` | `Forecast:Days`, `Forecast:Enabled` | `7`, `true` |

Bu .NET yapılandırma sistemiyle uyumludur — mevcut `IOptions<T>` bağlamaları olduğu gibi çalışmaya devam eder.

## Şifreleme desenleri

`EncryptKeyPatterns`, glob ifadelerinin listesidir. `*` segment sınırları boyunca herhangi sayıda karakteri eşler:

| Desen | Eşleşir |
|---|---|
| `ConnectionStrings:*` | `ConnectionStrings:Default`, `ConnectionStrings:ReadOnly` |
| `*:Password` | `Auth:Password`, `Database:Admin:Password` |
| `Auth:*Token` | `Auth:AccessToken`, `Auth:RefreshToken` |

Eşleştirme büyük/küçük harf duyarsızdır.

## Idempotency (Yinelenebilirlik)

Varsayılan olarak `Overwrite = true` — geçişin tekrar çalıştırılması eşleşen satırları değiştirir. Elle düzenlenmiş değerleri korumak için `Overwrite = false` yapın; sonuç `KeysSkipped` raporlar.

## Önerilen iş akışı

1. Configurite'ı bir feature dalında, geçiş çağrısını `if (!File.Exists(dbPath))` ile koruyarak ekle.
2. Lokalde bir kez çalıştır ve oluşan `appsettings.db` dosyasını Git'e koyma. Şifreli değerler ana anahtar olmadan işe yaramaz, ama geri kalan her şey okunur ve eski kopyalar geçmişte kalır. Dosyayı koddan ayrı dağıt.
3. Eski `appsettings*.json` dosyalarını sil (veya acil rollback için sakla).
4. Bir sonraki commit'ten önce `*.db`, `*.db-journal`, `*.db-wal`, `*.db-shm` desenlerini `.gitignore`'a ekle.
