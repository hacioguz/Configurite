# Anahtar rotasyonu

## Neden rotasyon?

Ana anahtarlar sızar. Uyumluluk rejimleri periyodik rotasyon ister. Yerleşik bir rotator, manuel SQL veya elle yazılmış script'ler olmadan ana anahtarı değiştirmenizi sağlar.

## API

```csharp
using var rotator = new ConfiguriteKeyRotator(dbPath);
var result = rotator.Rotate(oldMasterKey: "eski", newMasterKey: "yeni");

Console.WriteLine($"{result.RowsRotated} satır yeni anahtar altında yeniden şifrelendi.");
```

## Atomicity garantisi

Bütün yazmalar tek bir SQLite işleminin (transaction) içinde yapılır:

![Satırlar çözülür, sonra salt ve bütün satırlar tek transaction içinde yeniden yazılır; hata olursa eski anahtara dönülür](../images/key-rotation.tr.svg)

*Bazı satırların yeni, bazılarının eski anahtarda kaldığı bir durum oluşmaz.*

1. **Okuma fazı** — veritabanı yazmaya kilitlenir, her `IsEncrypted = 1` satırı eski anahtarla bellekte çözülür.
2. **Yazma fazı** — taze 32-byte salt yazılır, sonra her satır yeni anahtar altında şifreli metinle değiştirilir.
3. **Commit** — yalnızca her satır başarılı olduğunda.

Bir şey başarısız olursa — yanlış eski anahtar, IO hatası, süreç çökmesi — transaction geri alınır ve veritabanı tamamen **eski** anahtarda kalır. Yarı rotasyon durumu yoktur.

İlk satır okunmadan önce yazma kilidi alınır; başka bir sürecin kaydetmekte olduğu değer ya rotasyona girer ya da bekler. Elinde hâlâ **eski** anahtar olan bir süreç ise sonradan onunla yazabilir ve o değeri artık kimse okuyamaz. Devam etmeden önce bu süreçleri durdurun ya da yeniden başlatın.

Rotasyon, eski sürümlerin değerlerini de [satırına bağlı](encryption.md#satırına-bağlıdır) biçime çevirir.

## Tarif: zamanlanmış rotasyon

```csharp
public sealed class KeyRotationJob(ILogger<KeyRotationJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var oldKey = Environment.GetEnvironmentVariable("CONFIGURITE_OLD_KEY")!;
                var newKey = Environment.GetEnvironmentVariable("CONFIGURITE_MASTER_KEY")!;

                using var rotator = new ConfiguriteKeyRotator(dbPath);
                var result = rotator.Rotate(oldKey, newKey);

                log.LogInformation("{Count} satır rotasyona girdi", result.RowsRotated);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Rotasyon başarısız; veritabanı değişmedi.");
            }

            await Task.Delay(TimeSpan.FromDays(90), stoppingToken);
        }
    }
}
```

## Sınır durumlar

| Senaryo | Davranış |
|---|---|
| Henüz şifreli satır yok | Transaction yine de salt'ı yeniler. `RowsRotated = 0`. |
| Sadece düz değer içeren ve hiç salt yazılmamış DB | `InvalidOperationException` ("rotasyona alınacak şey yok"). |
| Yanlış eski anahtar | `CryptographicException`; veritabanı değişmedi. |
| Boş `oldMasterKey` veya `newMasterKey` | `ArgumentException`. |
| Aynı eski + yeni anahtar | İzinli — salt yine rotasyona girer, ciphertext'ler değişir. |

## Hot reload ile birleştirme

Çalışan uygulama, açılışta kurduğu çözücüyü kullanmaya devam eder. `ReloadOnChange = true` olsa bile rotasyondan sonraki yüklemeler başarısız olur ve uygulama elindeki değerleri sunmayı sürdürür. `ConfiguriteOptions.MasterKey` (veya `CONFIGURITE_MASTER_KEY`) değerini yeni anahtara çevirip uygulamayı yeniden başlatın.
