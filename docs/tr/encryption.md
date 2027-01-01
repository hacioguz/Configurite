# Şifreleme modeli

## Algoritma

| Katman | Tercih | Gerekçe |
|---|---|---|
| Şifre | **AES-256-GCM** | Authenticated encryption — kurcalama çözüm sırasında hata fırlatır. .NET 8'de native `AesGcm`. |
| KDF | **PBKDF2-HMAC-SHA256** | BCL-native (üçüncü parti yok). |
| İterasyon | **600 000** | OWASP'ın PBKDF2-HMAC-SHA256 için önerdiği sayı. Eski sürümlerin değerleri 200 000 kullanır. |
| DB başına salt | **32 byte** rastgele | `Metadata.EncryptionSalt`'ta şifresiz saklanır. |
| Değer başına nonce | **12 byte** rastgele | Aynı düz metin asla aynı şifreli metni üretmez. |
| Auth tag | **16 byte** | GCM standardı. |

## Diskte düzen (her şifreli değer)

![Ana anahtar ve salt veri anahtarını verir; AES-256-GCM değeri şifreler ve satırına bağlar, sonuç nonce, şifreli metin ve etiket olarak saklanır](../images/encryption.tr.svg)

*Nonce ve salt gizli değildir. Gizli olan yalnız ana anahtardır.*

```
"v2:" + base64( nonce(12) ‖ ciphertext(n) ‖ tag(16) )
```

`Configuration` tablosunda bir satır:

| Sütun | Şifreli değer | Düz değer |
|---|---|---|
| `Key` | `ConnectionStrings:Default` | `AppName` |
| `Value` | `v2:dhO+FTdRdGm…` | `Configurite Demo` |
| `IsEncrypted` | `1` | `0` |

## Satırına bağlıdır

Etiket, anahtar adını ve ortamı da doğrular. `Production` ortamındaki `Db:Password` için şifrelenen değer yalnız orada çözülür. Başka bir anahtara ya da ortama kopyalanırsa `CryptographicException` fırlatır. Anahtar adında büyük/küçük harf fark etmez; ortam adı birebir aynı olmalıdır.

Sonuçları:

- Şifreli değerleri SQL ile satırlar arasında kopyalamayın. `configurite set --encrypt` kullanın.
- **Aynı satırın eski değerini** geri koymak, bir sonraki rotasyona kadar hâlâ mümkündür.

### Eski sürümden yükseltme

Eski sürümler değerleri `v2:` öneki ve bu bağ olmadan yazıyordu. O değerler okunmaya devam eder. Bundan önceki sürümler ise `v2:` değerlerini okuyamaz; aynı veritabanını kullanan bütün uygulamaları ve CLI'yi birlikte yükseltin, sonra:

1. Şifreli satırların beklediğiniz gibi olduğunu kontrol edin (`configurite list <db> --reveal`, sonra her ortam için `--env` ile yeniden). Rotasyon her değeri o anda bulunduğu satıra bağlar.
2. `configurite rotate` çalıştırın. Bütün değerler yeni biçimde yeniden yazılır.
3. `RejectUnboundValues = true` yapın.

```csharp
builder.Configuration.AddConfigurite(opts =>
{
    opts.DatabasePath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.db");
    opts.RejectUnboundValues = true;
    opts.RequireEncryptedKeys.Add("ConnectionStrings:*");
    opts.RequireEncryptedKeys.Add("*:Password");
});
```

`RequireEncryptedKeys`, asla düz metin olarak durmaması gereken anahtarları belirtir. Biri düz metinse açılışta yükleme başarısız olur; hot reload sırasında ise uygulama son geçerli değerleri kullanmayı sürdürür ve hatayı günlüğe yazar.

## Ana anahtar çözümlemesi

```text
ConfiguriteOptions.MasterKey  ──►  CONFIGURITE_MASTER_KEY env  ──►  ~/.configurite/master.key
```

Bir satır `IsEncrypted = 1` ama resolver hiçbir şey döndürmüyorsa, `Load()` mevcut kaynakları açıklayan bir `InvalidOperationException` fırlatır.

## Anahtar rotasyonu

1. Eski anahtarla çöz (yapılandırmayı normal şekilde yükle).
2. Her `IsEncrypted = 1` satırı oku.
3. Yeni anahtar + taze üretilmiş salt ile yeniden şifrele.
4. `Metadata.EncryptionSalt` değerini değiştir ve satırı yeniden yaz.

`ConfiguriteKeyRotator` ve `configurite rotate` bunların hepsini tek adımda yapar; bkz. [Anahtar rotasyonu](key-rotation.md).

## Tehdit modeli

Configurite **şuna karşı** korur:

- Diskten SQLite dosyasını okuyan saldırgan (yedek bant, sızdırılmış konteyner imajı, kayıp dizüstü).
- Veritabanını sızdıran yanlış yapılandırılmış bir Git push (gözle taranacak düz metin yok).
- Şifreli bir değerin baytlarının değiştirilmesi ya da değerin başka bir anahtardan veya ortamdan kopyalanması.

Configurite **şuna karşı korumaz**:

- Hem veritabanı dosyasına hem ana anahtara sahip saldırgan.
- Veritabanına yazabilen ve düz değerleri değiştiren, satır silen ya da aynı anahtarın eski değerini geri koyan saldırgan; bkz. [Güvenlik mimarisi](security.md).
- Çalışan sürecin bellek dump'ı.
- Encryptor'ı değiştiren ele geçirilmiş uygulama binary'si.

Derinlemesine savunma için Configurite'ı OS düzeyi gizli depolarla (Vault, KMS, Keychain) birleştirin.
