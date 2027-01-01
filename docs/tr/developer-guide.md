# Geliştirici kılavuzu

Bu kılavuz, küçük bir web API'sini boş klasörden canlı ortama kadar Configurite ile götürür. Örnekler .NET 10 ile yazıldı; başka bir sürümde yalnız paket hattı değişir. Ayrıntılar için her bölümde ilgili sayfaya bağlantı var.

1. [Size uygun mu?](#1-size-uygun-mu)
2. [Kurulum ve ana anahtar](#2-kurulum-ve-ana-anahtar)
3. [JSON dosyalarını taşıma](#3-json-dosyalarını-taşıma)
4. [Ayarları okuma](#4-ayarları-okuma)
5. [Ortamlar ve öncelik sırası](#5-ortamlar-ve-öncelik-sırası)
6. [Değer değiştirme](#6-değer-değiştirme)
7. [Sırları koruma](#7-sırları-koruma)
8. [Test yazma](#8-test-yazma)
9. [Canlı ortam](#9-canlı-ortam)
10. [Ana anahtarı değiştirme](#10-ana-anahtarı-değiştirme)
11. [Sorun giderme](#11-sorun-giderme)

## 1. Size uygun mu?

![Üç soru: sır yöneticiniz varsa onu kullanın; ayarları birden fazla makine paylaşacaksa PostgreSQL deposu; yeniden başlatınca silinmeyen klasör yoksa Configurite uygun değil; diğer durumda SQLite ile kullanın](../images/guide-decision.tr.svg)

*Configurite, tek yerde çalışan ve sır yöneticisi olmayan uygulamalar içindir.*

Seçtiğiniz değerleri şifreler, kalanını okunur bırakır. Hem veritabanını hem anahtarı ele geçiren ya da sürecinizin belleğini okuyabilen birine karşı korumaz. Neyi engelleyip neyi engellemediği [tehdit modelinde](security.md) yazıyor.

## 2. Kurulum ve ana anahtar

```bash
dotnet new webapi --use-controllers --no-openapi -o ShopApi
cd ShopApi
dotnet add package Configurite
dotnet tool install -g Configurite.Cli
```

Kendi makinenizde bir ana anahtar oluşturun:

```bash
mkdir -p ~/.configurite
openssl rand -base64 32 > ~/.configurite/master.key
chmod 600 ~/.configurite/master.key
```

![Anahtar önce MasterKey seçeneğinde, sonra CONFIGURITE_MASTER_KEY değişkeninde, sonra anahtar dosyasında aranır; ilk bulunan kullanılır](../images/guide-master-key.tr.svg)

*Kendi makinenizde en kolayı anahtar dosyası. Canlı ortamda anahtar bir sırdan gelir, 9. bölüme bakın.*

Her ortam için ayrı anahtar kullanın ve önemli olanların kopyasını saklayın. Kaybolan anahtar geri getirilemez, onunla şifrelenen değerler de.

## 3. JSON dosyalarını taşıma

Projede şu iki dosyanın olduğunu düşünelim. `appsettings.json`:

```json
{
  "AppName": "Shop",
  "Mail": { "Host": "localhost", "Port": 25, "Password": "dev-password" }
}
```

`appsettings.Production.json`:

```json
{
  "Mail": { "Host": "smtp.shop.local", "Password": "prod-password" }
}
```

Parolaları şifreleyerek veritabanına taşıyın:

```bash
configurite migrate ./appsettings.db . --encrypt "ConnectionStrings:*" --encrypt "*:Password" --encrypt "*:ApiKey"
```

![Üç appsettings dosyası satırlara dönüşür; ortamı dosya adı belirler, desene uyan anahtarlar şifrelenir](../images/migration.tr.svg)

*Ortam dosya adından, şifreleme desenlerden gelir.*

Sonuca bakın, sonra JSON dosyalarını silin:

```bash
configurite list ./appsettings.db
configurite list ./appsettings.db --env Production
```

`--env` verilmezse yalnız hiçbir ortama ait olmayan satırlar listelenir.

Veritabanını Git'e koymayın. İçindeki parolalar şifreli, ama geri kalan her şey okunur ve eski bir kopya geçmişte sonsuza kadar kalır. `.gitignore` dosyasına ekleyin:

```text
*.db
*.db-wal
*.db-shm
*.key
```

Diğer desenler ve seçenekler: [appsettings.json'dan geçiş](migration.md).

## 4. Ayarları okuma

`MailOptions.cs`:

```csharp
namespace ShopApi;

public sealed class MailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string Password { get; set; } = "";
}
```

`Program.cs`:

```csharp
using Configurite;
using ShopApi;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");

builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath   = dbPath;
    opts.Environment    = builder.Environment.EnvironmentName;
    opts.ReloadOnChange = true;
});

builder.Services.Configure<MailOptions>(builder.Configuration.GetSection("Mail"));
builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.Run();
```

Yolu yukarıdaki gibi tam verin. Göreli yol derleme çıktısı klasörüne göre çözülür; yanlış yol da hata vermez, boş bir veritabanı açar.

`Controllers/MailController.cs`:

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ShopApi.Controllers;

[ApiController]
[Route("mail")]
public sealed class MailController(IOptionsSnapshot<MailOptions> mail) : ControllerBase
{
    [HttpGet("server")]
    public string Server() => $"{mail.Value.Host}:{mail.Value.Port}";
}
```

`Program.cs` dışında hiçbir yer Configurite'ı bilmiyor. Parola `mail.Value.Password` içinde çözülmüş olarak gelir.

![Değişiklikten sonra IConfiguration ve IOptionsMonitor yeni değeri hemen, IOptionsSnapshot sonraki istekte, IOptions yeniden başlatınca verir](../images/guide-options.tr.svg)

*Controller'larda `IOptionsSnapshot`, singleton sınıflarda `IOptionsMonitor` kullanın.*

## 5. Ortamlar ve öncelik sırası

![Ortamsız satırlarla Production satırları birleşir; Production satırı aynı anahtarlı satırın yerine geçer](../images/guide-environments.tr.svg)

*Geçerli ortamın satırı, ortamsız satıra üstün gelir.*

Şaşırtan durumların çoğu iki ayrıntıdan çıkar:

- **Ortam adı büyük/küçük harfe duyarlıdır.** `Production` için kaydedilen satırlar, uygulama `production` olarak çalışırken yüklenmez.
- **Son eklenen kaynak kazanır.** `AddConfigurite` varsayılan kaynaklardan sonra eklendiği için ortam değişkenlerini ve komut satırı argümanlarını ezer. Son sözü onlar söylesin istiyorsanız arkasından yeniden ekleyin:

```csharp
builder.Configuration.AddEnvironmentVariables();
```

## 6. Değer değiştirme

Komut satırından:

```bash
configurite set ./appsettings.db Mail:Host smtp2.shop.local --env Production
```

![Değişikliği bir dosya olayı ya da saniyelik denetim fark eder, 250 ms sonra veritabanı yeniden okunur](../images/hot-reload.tr.svg)

*`ReloadOnChange` açıkken çalışan uygulama değişikliği yaklaşık 1,5 saniyede görür.*

`set` değeri argüman olarak alır; değer kabuk geçmişinize ve işlem listesine düşer. Sunucu adı için sorun değil, sırlar için yönetim panelini kullanın.

### Yönetim panelini ekleme

```bash
dotnet add package Configurite.AdminUI
```

Panelin **kendi girişi yoktur**. Açabilen herkes sırlarınızı okur; bu yüzden uygulamanızda zaten olan oturumun arkasına koyun. `Program.cs` içinde `builder.Build()` satırından önce:

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddConfiguriteAdmin(opts => opts.DatabasePath = dbPath);
builder.Services.AddAuthorization(opts =>
    opts.AddPolicy("ConfiguriteAdmin", policy => policy.RequireRole("Admin")));
```

sonrasında:

```csharp
app.MapConfiguriteAdmin("/configurite-admin").RequireAuthorization("ConfiguriteAdmin");
```

Dosyanın başına `using Configurite.AdminUI;` ekleyin.

![Yönetim panelinin Anahtarlar sayfası: ortam süzgeci ve şifreli değerlerin Göster'e basılana kadar gizli kaldığı anahtar tablosu](../images/guide-admin-panel.tr.png)

*Şifreli değerler biri Göster'e basana kadar gizlidir; basıldığı da denetim günlüğüne yazılır.*

CLI ile yapılan değişiklikler denetim günlüğüne yazılmaz. Ayrıntılar: [Yönetim paneli](admin-ui.md), [CLI aracı](cli.md).

## 7. Sırları koruma

![Ana anahtar ve salt veri anahtarını verir; AES-256-GCM değeri şifreler, satırına bağlar; sonuç nonce, şifreli metin ve etiket olarak saklanır](../images/encryption.tr.svg)

*Şifreli değer yalnız kendi anahtarında ve ortamında çözülür.*

Şifreleme sırrı gizler, ama veritabanına yazabilen birinin onu düz metinle değiştirmesini tek başına engellemez. Hangi anahtarların hep şifreli olması gerektiğini belirtin:

```csharp
builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath        = dbPath;
    opts.Environment         = builder.Environment.EnvironmentName;
    opts.ReloadOnChange      = true;
    opts.RejectUnboundValues = true;
    opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
    opts.RequireEncryptedKeys.Add("*:Password");
    opts.RequireEncryptedKeys.Add("*:ApiKey");
});
```

Artık bunlardan biri düz metinse uygulama açılmaz. Çalışırken olursa son geçerli değerleriyle devam eder ve günlüğe uyarı yazar; bunu görmek için `Logger` da verin: [Gözlemlenebilirlik](observability.md).

`RejectUnboundValues`, 8.1, 9.1 ve 10.1'den önceki sürümlerin yazdığı değerleri reddeder. Yeni projede hemen açın; eski projede [önce anahtarı değiştirin](encryption.md#eski-sürümden-yükseltme).

Ayarları kendi günlüğünüze yazmayın. Configurite çözülmüş bir değeri asla günlüğe yazmaz, ama `logger.LogInformation("{Mail}", mail.Password)` yazar.

## 8. Test yazma

Sınıfların çoğu `IOptions<MailOptions>` alır, onları test etmek için veritabanı gerekmez:

```csharp
var options = Options.Create(new MailOptions { Host = "test", Port = 2525 });
```

Yüklemenin kendisini test edecekseniz her teste kendi veritabanını ve anahtarını verin. Gerçek anahtarınızı testte kullanmayın:

```csharp
using Configurite;
using Configurite.Encryption;
using Configurite.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

public sealed class TestDatabase : IDisposable
{
    public const string Key = "only-for-tests-only-for-tests-1234";

    private readonly string _folder = Directory.CreateTempSubdirectory("shop-test-").FullName;

    public string FilePath => Path.Combine(_folder, "test.db");

    public TestDatabase()
    {
        var store = new SqliteConfiguriteStore(FilePath);
        store.EnsureSchema();
        store.Upsert("Mail:Host", "test", isEncrypted: false, environment: null);

        using var encryptor = ConfiguriteEncryption.CreateEncryptor(store, Key);
        store.Upsert("Mail:Password", encryptor.Encrypt("secret", "Mail:Password", null), isEncrypted: true, environment: null);
    }

    public IConfigurationRoot Load() => new ConfigurationBuilder()
        .AddConfigurite(opts =>
        {
            opts.DatabasePath = FilePath;
            opts.MasterKey    = Key;
        })
        .Build();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }
}
```

`ClearAllPools`, SQLite'ın açık tuttuğu bağlantıları kapatır; yoksa Windows dosyayı sildirmez.

## 9. Canlı ortam

![Ana anahtar bir sırdan gelir, veritabanı kalıcı birimde durur, ikisinin yedekleri ayrı yerde tutulur](../images/guide-deployment.tr.svg)

*Anahtar ve veritabanı hiçbir zaman birlikte taşınmaz.*

Üç kural her yerde geçerli:

- **Yönetim paneli yoksa okuma izni yeter.** Veritabanı dosyasını ve klasörünü uygulama için salt okunur yapın ya da birimi salt okunur bağlayın; CLI ile başka yerden yapılan değişiklikler yine gelir. Panel varsa ikisine de yazma izni gerekir, çünkü değerleri ve denetim günlüğünü panel yazar.
- **Başka kimse giremesin.** Uygulamayı kendi kullanıcısıyla çalıştırın, klasörü diğerlerine kapatın.
- **Bir veritabanı dosyası, bir örnek.** Dosyayı ağ paylaşımına koymayın. Birden fazla kopya çalışacaksa [PostgreSQL deposunu](postgres-backend.md) kendi yükleme kodunuzla kullanın.

Konum ve anahtar dosyası dışarıdan verilebilsin. `Program.cs` içindeki `dbPath` satırını değiştirin:

```csharp
var dbPath  = builder.Configuration["CONFIG_DB"] ?? Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
var keyFile = builder.Configuration["CONFIG_KEY_FILE"];
var masterKey = keyFile is null ? null : File.ReadAllText(keyFile).Trim();
```

ve anahtarı `AddConfigurite` seçeneklerine verin:

```csharp
    opts.MasterKey = masterKey;
```

Panel anahtarı oradan almaz. Paneli kullanıyorsanız ona da verin:

```csharp
builder.Services.AddConfiguriteAdmin(opts =>
{
    opts.DatabasePath = dbPath;
    opts.MasterKey    = masterKey;
});
```

`CONFIG_KEY_FILE` verilmezse anahtar 2. bölümdeki gibi aranır.

### Docker

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID
ENV CONFIG_DB=/data/appsettings.db
ENTRYPOINT ["dotnet", "ShopApi.dll"]
```

Veritabanını ve anahtarı `.dockerignore` dosyasına yazın, yoksa `COPY . .` onları derlemeye alır:

```text
*.db
*.db-*
*.key
bin
obj
```

Canlı ortamın anahtarını oluşturun, sonra veritabanınızın bu anahtarı kullanan bir kopyasını çıkarın:

```bash
openssl rand -base64 32 > ./prod.key
sqlite3 ./appsettings.db ".backup './prod.db'"
configurite rotate ./prod.db --old-file ~/.configurite/master.key --new-file ./prod.key
```

Bir birime kopyalayıp uygulamayı başlatın. `SHOP_PORT` için boş bir port seçin:

```bash
docker build -t shopapi .
docker run --rm --user root --entrypoint sh -v shop-data:/data -v "$PWD":/in:ro shopapi \
  -c 'cp /in/prod.db /data/appsettings.db && chown $APP_UID /data/appsettings.db && chmod 600 /data/appsettings.db'
docker run -d --name shopapi -p "127.0.0.1:${SHOP_PORT:-18473}:8080" -v shop-data:/data \
  -v "$PWD/prod.key":/run/secrets/configurite.key:ro -e CONFIG_KEY_FILE=/run/secrets/configurite.key shopapi
```

Kapsayıcının kullanıcısı `prod.key` dosyasını okuyabilmeli. Burada dosya, `CONFIGURITE_MASTER_KEY` değişkeninden iyidir; çünkü `docker inspect` değişkenleri gösterir.

### Kubernetes

Sırrı bir kez oluşturun. Chart ya da manifest yalnız adını bilir:

```bash
kubectl create secret generic shopapi-configurite --from-file=master.key=./prod.key
```

Deployment'ın önemli kısımları:

```yaml
spec:
  replicas: 1
  strategy:
    type: Recreate            # eski pod, yenisi veritabanını açmadan kapanır
  template:
    spec:
      securityContext:
        runAsNonRoot: true
        runAsUser: 1654       # .NET imajlarındaki APP_UID
        fsGroup: 1654         # birimi ve sırrı uygulamaya açar
      containers:
        - name: shopapi
          image: registry.example.com/shopapi:1.0.0
          env:
            - name: CONFIG_DB
              value: /data/appsettings.db
            - name: CONFIG_KEY_FILE
              value: /run/configurite/master.key
          volumeMounts:
            - { name: data, mountPath: /data }
            - { name: key, mountPath: /run/configurite, readOnly: true }
      volumes:
        - name: data
          persistentVolumeClaim:
            claimName: shopapi-data
        - name: key
          secret:
            secretName: shopapi-configurite
            defaultMode: 0440
```

İlk açılıştan önce veritabanını birime koyun: aynı claim'i aynı `securityContext` ile bağlayan kısa ömürlü bir pod çalıştırıp dosyayı `kubectl cp` ile kopyalayın. Yoksa uygulama orada boş bir veritabanı açar.

Birim `ReadWriteOnce` blok depolama olmalı. Pod'larınız böyle bir birim alamıyorsa SQLite onlar için doğru depo değildir.

### Yedekleme

Uygulama çalışırken son değişiklikler hâlâ `-wal` dosyasında olabilir. Yalnız `.db` dosyasını kopyalamayın, kopyayı SQLite alsın:

```bash
sqlite3 ./appsettings.db ".backup './backup.db'"
```

Anahtarı başka bir yerde saklayın ve geri yüklemeyi ihtiyaç doğmadan deneyin:

```bash
configurite list ./backup.db --env Production --reveal --master-key-file ./prod.key
```

`--reveal` sırları ekrana yazar; ekranı gören ya da çıktıyı toplayan birinin olmadığı yerde çalıştırın.

## 10. Ana anahtarı değiştirme

![Değerler tek işlemde eski anahtarla çözülüp yenisiyle şifrelenir; hata olursa eski anahtar geçerli kalır](../images/key-rotation.tr.svg)

*Ya bütün değerler yeni anahtara geçer ya da hiçbiri.*

1. Uygulamayı durdurun, yedek alın.
2. Anahtarı değiştirin:

   ```bash
   configurite rotate ./appsettings.db --old-file ./old.key --new-file ./new.key
   ```

3. Yeni anahtarı sırra ya da anahtar dosyasına yazın.
4. Uygulamayı başlatın, şifreli bir değeri okuduğunu görün.
5. Eski anahtarla alınmış yedeklere ihtiyacınız kalmadığında eski anahtarı silin.

Çalışır halde bırakılan uygulama eski değerleriyle devam eder, yeniden başlayana kadar yenilerini yükleyemez. Sızan şey sırrın kendisiyse bu adım yetmez, parolayı kaynağında da değiştirin. Ayrıntılar: [Anahtar rotasyonu](key-rotation.md).

## 11. Sorun giderme

| Gördüğünüz | Nedeni | Çözümü |
|---|---|---|
| Bütün ayarlar boş, hata yok | Yol yanlış, yeni ve boş bir veritabanı açıldı | Tam yol verin. Canlı ortamda `CreateIfMissing = false` yapın ki eksik dosya hata versin |
| `Configuration key '…' is encrypted but no master key was supplied` | Anahtar üç yerin hiçbirinde yok | Uygulamanın hangi kullanıcıyla çalıştığına bakın; anahtar dosyası o kullanıcının ev klasöründe aranır |
| `The encrypted value of '…' could not be verified` | Anahtar yanlış ya da değer başka bir satırdan kopyalanmış | Anahtarı `configurite get` ile deneyin. Satırı SQL ile kopyaladıysanız `set --encrypt` ile yeniden kaydedin |
| `… matches RequireEncryptedKeys but is stored in plain text` | Bir sır şifrelenmeden kaydedilmiş ya da biri onu değiştirmiş | Kimin değiştirdiğini bulun, sonra şifreleyin |
| `… is in the older format that is not bound to its key` | Değer 8.1, 9.1 veya 10.1'den önceki bir sürümden kalma | `configurite rotate` çalıştırın |
| `attempt to write a readonly database` | Yazma izni yokken bir şey kaydediliyor, örneğin yönetim panelinde | Uygulamanın kullanıcısına dosya ve klasör için yazma izni verin |
| `… is read-only, and its …` | Şema eski bir sürümden kalma ya da son değişiklikler hâlâ `-wal` dosyasında | Yazma izni olan bir kullanıcıyla bir kez `configurite list` çalıştırın |
| `UNIQUE constraint failed: Configuration.Key` | Yükseltilmiş veritabanına eski bir sürüm yazıyor | Veritabanını kullanan her şeyi yükseltin |
| Production değeri kullanılmıyor | Ortam adı farklı, çoğu zaman yalnız harf büyüklüğü | `configurite list --env` komutunu `ASPNETCORE_ENVIRONMENT` değerini aynen yazarak çalıştırın |
| Ortam değişkeni etkisiz | Configurite en son eklendi, o kazanıyor | Arkasından `AddEnvironmentVariables()` ekleyin |
| Değişiklik gelmiyor | `ReloadOnChange` kapalı ya da sınıf `IOptions<T>` kullanıyor | 4. bölümdeki çizime bakın. Sonra günlükte `hot-reload failed` arayın |
| Yönetim paneli `400` dönüyor | Formun süresi dolmuş ya da örnekler Data Protection anahtarlarını paylaşmıyor | Sayfayı yenileyin; [anahtarları paylaşın](admin-ui.md#siteler-arası-istek-sahteciliği-csrf) |
