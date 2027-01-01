# API referansı

> Belirtilen sürümler `Configurite` 1.0'da kararlıdır.

## `Configurite` namespace

### `ConfigurationBuilderExtensions.AddConfigurite`

```csharp
IConfigurationBuilder AddConfigurite(this IConfigurationBuilder builder, string databasePath);
IConfigurationBuilder AddConfigurite(this IConfigurationBuilder builder, Action<ConfiguriteOptions> configure);
```

### `ConfiguriteOptions`

| Özellik | Varsayılan | Amaç |
|---|---|---|
| `DatabasePath` | `"appsettings.db"` | Mutlak veya göreli yol. Göreli olanlar `AppContext.BaseDirectory` altında çözülür. |
| `Environment` | `null` | Yüklemeyi `Environment IS NULL` veya `Environment = …` olan satırlara sınırlar. |
| `CreateIfMissing` | `true` | Yoksa dosyayı + şemayı oluşturur. |
| `Optional` | `false` | Dosya yok ve `CreateIfMissing = false` ise hata yerine boş döndür. |
| `MasterKey` | `null` | En yüksek öncelikli ana anahtar kaynağı. |
| `RequireEncryptedKeys` | boş | Şifreli olması zorunlu anahtarların glob desenleri; biri düz metinse yükleme başarısız olur. |
| `RejectUnboundValues` | `false` | Satırına bağlı olmayan eski biçimdeki değerleri reddeder. `rotate` sonrasında açın. |
| `ReloadOnChange` | `false` | Hot reload'u etkinleştir (dosya sistemi olayları ve saniyelik kontrol). |

### `SqliteConfigurationProvider`

`IConfigurationProvider, IDisposable`. İleri senaryolar için public — çoğu kullanıcı `AddConfigurite` üzerinden gider. Dispose, türetilmiş veri anahtarını sıfırlar ve izleyiciyi durdurur.

### `SqliteConfigurationSource`

`IConfigurationSource`. `ConfiguriteOptions Options { get; set; }` taşır.

## `Configurite.Storage` namespace

### `IConfiguriteStore`

Bir Configurite veritabanı üzerinde stabil okuma/yazma API'si. Yönetim UI'ları, özel CLI'lar, geçiş script'leri yazmak için kullanın.

```csharp
void EnsureSchema();
IReadOnlyDictionary<string, ConfigEntry> ReadAll(string? environment);
bool TryGet(string key, string? environment, out ConfigEntry entry);
void Upsert(string key, string value, bool isEncrypted, string? environment);
int  Delete(string key, string? environment);
string? ReadMetadata(string key);
void WriteMetadata(string key, string value);
```

### `SqliteConfiguriteStore`

`IConfiguriteStore` uygulaması. Constructor: `(string databasePath)`. Çağrılar arasında stateless — her metot kendi bağlantısını açar.

### `ConfigEntry`

```csharp
public readonly record struct ConfigEntry(string Value, bool IsEncrypted, string? Environment);
```

`IsEncrypted = false` ise `Value` düz metindir, true ise şifreli yüktür (`v2:` + base64).

## `Configurite.Encryption` namespace

### `IConfigEncryptor`

```csharp
string Encrypt(string plaintext);
string Decrypt(string ciphertext);

string Encrypt(string plaintext, string key, string? environment);
string Decrypt(string ciphertext, string key, string? environment);
```

`key` ve `environment` alan metotları kullanın: değer yalnız o satır için çözülür, eski sürümlerin değerleri de okunur. Kısa olan ikisi eski, bağlı olmayan biçimle çalışır. Yeni metotları yazmayan özel bir uygulama `NotSupportedException` fırlatır.

### `AesGcmConfigEncryptor`

`IConfigEncryptor, IDisposable`. Constructor: `(string masterKey, byte[] salt)`. Static helper: `GenerateSalt()` 32 rastgele byte döndürür; `IsBound(string ciphertext)` değerin satırına bağlı olup olmadığını söyler. Veri anahtarı ilk kullanımda türetilir.

### `ConfiguriteEncryption`

```csharp
static AesGcmConfigEncryptor  CreateEncryptor(IConfiguriteStore store, string? explicitMasterKey = null);
static AesGcmConfigEncryptor? TryCreateEncryptor(IConfiguriteStore store, string? explicitMasterKey = null);
```

Üst seviye yardımcı: ana anahtarı çözer (açık → env var → anahtar dosyası), DB başına saltı okur/oluşturur ve hazır bir `AesGcmConfigEncryptor` döndürür. `Create` anahtar yoksa hata fırlatır; `Try` `null` döner.

### `ConfiguriteKeyRotator`

```csharp
ConfiguriteKeyRotator(string databasePath);
KeyRotationResult Rotate(string oldMasterKey, string newMasterKey);
```

Atomik — bkz. [Anahtar rotasyonu](key-rotation.md). `KeyRotationResult(int RowsRotated)` döner.

### `MasterKeyResolver`

```csharp
const string EnvironmentVariableName = "CONFIGURITE_MASTER_KEY";

static string? Resolve(string? explicitKey = null);
static string  Require(string? explicitKey = null); // kaynak yoksa hata
static string  DefaultKeyFilePath();                // ~/.configurite/master.key
```

## `Configurite.Migration` namespace

### `JsonToSqliteMigrator`

```csharp
JsonToSqliteMigrator(string databasePath, string? masterKey = null);

MigrationResult MigrateFile(string jsonPath, MigrationOptions? options = null);
MigrationResult MigrateDirectory(string directory, string baseFileName = "appsettings", MigrationOptions? options = null);
```

`IDisposable` — alttaki encryptor'u serbest bırakır.

### `MigrationOptions`

| Özellik | Varsayılan | Amaç |
|---|---|---|
| `EncryptKeyPatterns` | boş | Değerlerinin şifreleneceği glob desenleri. |
| `Overwrite` | `true` | False ise mevcut satırlar korunur ve `KeysSkipped` olarak sayılır. |
| `EnvironmentOverride` | `null` | Dosya adından çıkarmak yerine environment sütununu zorlar. |

### `MigrationResult`

```csharp
record MigrationResult(int FilesProcessed, int KeysWritten, int KeysEncrypted, int KeysSkipped);
```

## SQLite şeması

```sql
CREATE TABLE Configuration (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    Key         TEXT    NOT NULL,
    Value       TEXT    NOT NULL,
    IsEncrypted INTEGER NOT NULL DEFAULT 0,
    Environment TEXT,
    CreatedUtc  TEXT    NOT NULL DEFAULT (datetime('now')),
    UpdatedUtc  TEXT    NOT NULL DEFAULT (datetime('now')),
    UNIQUE(Key, Environment)
);

CREATE INDEX IX_Configuration_Environment ON Configuration(Environment);

-- Global anahtar başına tek satır (şema v3)
CREATE UNIQUE INDEX UX_Configuration_GlobalKey ON Configuration(Key) WHERE Environment IS NULL;

CREATE TABLE Metadata (
    Key   TEXT PRIMARY KEY,
    Value TEXT NOT NULL
);
-- Bilinen anahtarlar: SchemaVersion, EncryptionSalt (base64), EncryptionAlgorithm.
```
