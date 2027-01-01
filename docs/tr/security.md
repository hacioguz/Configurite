# Güvenlik mimarisi

> Son inceleme: 2027-01-01 (Configurite 8.1 / 9.1 / 10.1 / 11.1)

Bu doküman güvenlik mühendisleri, denetçiler ve hassas iş yükleri için Configurite'ı değerlendiren operatörler içindir.

## Özet

- **Algoritmalar**: AES-256-GCM (authenticated encryption) + PBKDF2-HMAC-SHA256 (600 000 iterasyon).
- Veritabanı başına **32 byte salt** + her şifrelemede **12 byte nonce**.
- Ana anahtar **veritabanında asla saklanmaz**.
- Değiştirilmiş ya da başka bir anahtardan veya ortamdan kopyalanmış şifreli metin okunurken hata verir (GCM etiketi).
- Doğrudan ve dolaylı paketlerde bilinen güvenlik açığı yok (`dotnet list package --vulnerable`, 2027-01-01); CI bu denetimi her çalışmada yineler.

## Kriptografik primitifler

| Katman | Tercih | Standart | Neden |
|---|---|---|---|
| Simetrik şifre | AES-256-GCM | NIST SP 800-38D | Authenticated encryption; FIPS-onaylı; .NET 8+'de native (`AesGcm`). |
| Anahtar türetimi | PBKDF2-HMAC-SHA256, 600 000 iter | RFC 8018 / OWASP | BCL-native (üçüncü parti crypto bağımlılığı yok); OWASP'ın önerdiği sayı. |
| Nonce | 12 byte rastgele | NIST SP 800-38D §8.2 | GCM standardı; `RandomNumberGenerator.GetBytes` (CSPRNG). |
| Salt | DB başına 32 byte rastgele | OWASP önerisi | `Metadata.EncryptionSalt`'ta şifresiz saklanır. |
| Auth tag | 16 byte (varsayılan) | NIST SP 800-38D | GCM standardı; tam bütünlük garantisi. |

### Neden Argon2id değil?

Argon2id GPU saldırılarına daha dayanıklıdır, ama .NET BCL'de yoktur. Üçüncü parti bir kripto paketi güven yüzeyini büyüteceği için PBKDF2 kullanıyoruz.

İterasyon sayısı ancak ana anahtar tahmin edilebiliyorsa önem taşır. Aşağıda önerildiği gibi en az 32 karakterlik rastgele bir anahtar kaba kuvvetle bulunamaz. Akılda kalan bir parola ise 600 000 iterasyonda bile bulunabilir, kullanılmamalıdır.

### Ciphertext düzeni

```
"v2:" + base64( nonce(12) ‖ ciphertext(n) ‖ tag(16) )
```

Kesilmiş, kurcalanmış veya kısa bir yük okunduğunda `CryptographicException` fırlatır — provider bunu yapılandırma yükleme hatası olarak yansıtır, eksik değer olarak değil.

## Tehdit modeli

### Varlıklar

| Varlık | Hassasiyet |
|---|---|
| Düz yapılandırma değerleri (özellikle ConnectionStrings, ApiKeys, Passwords gibi sırlar) | Yüksek |
| Ana anahtar | Kritik |
| SQLite veritabanı dosyası | Orta (şifreli sırlar ana anahtarsız işe yaramaz) |
| Denetim günlüğü | Orta (operasyonel meta veriyi açığa çıkarır) |

### Güven sınırları

![Ana anahtarı tutan iki yerin, uygulamanın ve CLI'nin çevresindeki altı güven sınırı](../images/trust-boundaries.tr.svg)

*Ana anahtar yalnız uygulamada ve CLI'de bulunur. Kesikli çizginin dışındaki hiçbir şeye güvenilmez.*

| # | Sınır | Ne geçer | Bugün ne koruyor | Ne hâlâ açık |
|---|---|---|---|---|
| 1 | Tarayıcı → yönetim paneli | Formlar, gösterilen sırlar | Her yazmada antiforgery belirteci; çıktı HTML olarak kodlanır; değer gösterme denetim günlüğüne yazılır | Panelin **kendi girişi yoktur**. `RequireAuthorization` eklenmezse panele ulaşan herkes sırları okur. |
| 2 | Operatör → CLI | Ana anahtar, düz değerler | `--master-key-file` ve standart girdi, anahtarı süreç listesinden uzak tutar | `set` **değeri** argüman olarak alır; değer süreç listesinde ve kabuk geçmişinde görünür. CLI ile yapılan değişiklikler **denetim günlüğüne yazılmaz**. |
| 3 | Süreç ↔ SQLite dosyası | Satırlar, salt, denetim günlüğü | AES-256-GCM, dosya izinleri | Dosyaya yazabilen biri düz satırları değiştirebilir, satır silebilir, günlüğü düzenleyebilir. |
| 4 | Süreç ↔ PostgreSQL | Aynısı, ağ üzerinden | Değerler süreçten çıkmadan şifrelenir; ana anahtar hiç gönderilmez | Tablolara yazabilen biri için 3 ile aynı. TLS bağlantı dizenize bağlıdır: `SSL Mode=VerifyFull` kullanın. |
| 5 | Yayın hattı → projeniz | NuGet paketleri | Commit'e sabitlenmiş action'lar, paket kilit dosyaları, salt okunur CI jetonu, CodeQL, Dependabot, elle onayın ardından bir saatlik NuGet anahtarı, her paket için SBOM ve imzalı köken belgesi | Köken belgesini sizin yerinize kimse denetlemez; [nasıl doğrulanacağına](https://github.com/hacioguz/Configurite/blob/main/SECURITY.tr.md#bir-sürümü-doğrulama) bakın. |
| 6 | Sır deposu → süreç | Ana anahtar | Çözümleme zinciri: ortam değişkeni, anahtar dosyası, kasa | Anahtar, uygulama çalıştığı sürece bellekte kalır. |

### Saldırgan yetenekleri — KORUNUR

| Senaryo | Hafifletme |
|---|---|
| Saldırgan SQLite dosyasını diskten okur | Ana anahtar olmadan şifreli değerler işe yaramaz. |
| SQLite dosyası yedek banta, konteyner imajına veya Git'e sızdı | Aynı — encryption-at-rest. |
| Saldırgan saklı şifreli metni bozar (bit değiştirme, kesme) | GCM tag doğrulaması başarısız; hata fırlar. |
| Saldırgan şifreli metni başka bir anahtara veya ortama taşır | Etiket ikisini de doğrular; değer çözülmez (`v2:` değerleri, bkz. A2). |
| Saldırgan şifreli satırı düz metinle değiştirir | `RequireEncryptedKeys` içindeki anahtarlarda yükleme başarısız olur. |
| Saldırgan, son anahtar rotasyonundan önceki bir şifreli metni geri koyar | Rotasyon salt'ı değiştirir; eski değer artık çözülmez. |
| Başka bir site, oturumu açık yöneticinin tarayıcısından yönetim formlarını gönderir (CSRF) | Geçerli antiforgery belirteci olmayan yazmalar `400` alır. |
| Saldırgan, silinen ya da değiştirilen değerleri SQLite dosyasının boş alanında arar | Üzerlerine sıfır yazılır (`secure_delete`). Son bağlantı kapanana kadar `-wal` dosyasında bir kopya kalabilir; yedeklerdeki kopyalar durur. |
| Saldırgan aynı plaintext'in birden fazla şifrelemesini gözler | Şifreleme başına rastgele nonce — ciphertext'ler farklı. |

### Saldırgan yetenekleri — KORUNMAZ

| Senaryo | Öneri |
|---|---|
| Veritabanına yazabilen saldırgan, aynı anahtarın eski şifreli metnini geri koyar | Yazma yetkisini sınırlayın; sır değişince rotasyon yapın. Bkz. A2. |
| Veritabanına yazabilen saldırgan, düz satırları değiştirir ya da satır siler | Yazma yetkisini sınırlayın. Bkz. A3. |
| Ana anahtarın süreç ortamından okunması (örn. `/proc/<pid>/environ`) | Anahtar dosyası veya sır yöneticisi kullanın. |
| Saldırgan hem DB dosyasına **hem de** ana anahtara sahip | Ana anahtarı OS-düzeyi gizli yöneticisinde tut (Vault, KMS, Keychain); asla bir arada bulundurma. |
| Çalışan sürecin bellek dump'ı | OS-düzeyi sıkılaştırma. |
| Ele geçirilmiş uygulama binary'si | Kod imzalama + supply-chain kontrolleri. |
| AES-GCM'e side-channel saldırılar (timing, cache) | AES-NI donanımı kullan (x64/arm64'te varsayılan). |
| Uygulama düzeyinde ana anahtar brute force | Yüksek entropili ana anahtar kullan (≥ 32 karakter rastgele). |
| DB write erişimi olan saldırgan tarafından denetim günlüğü tahrifi | Denetim günlüğü aynı DB'de; kriptografik zincir yok. |

### Spesifik saldırı senaryoları

#### A1: Geliştirici yanlışlıkla `appsettings.db`'yi commit eder

✅ **Hafifletilmiş**. Ana anahtar olmadan ciphertext'leri kurtarmak hesaplama açısından yapılamaz (AES-256 + taze salt üzerinde PBKDF2 600 K iter). Düz değerler (`AppName`, `Logging:LogLevel:Default`) şema gereği görülür — sadece hassas yollar şifrelenmeli.

#### A2: Saldırgan şifreli metni başka bir anahtara taşır

✅ `v2:` biçimindeki değerler için **hafifletilmiş**. Ana anahtarı bilmeyen ama veritabanına yazabilen biri, `Db:Password` değerini uygulamanın sayfada gösterdiği bir anahtara kopyalayabilirdi. Anahtar adı ve ortam artık etiketin doğruladığı verinin parçası olduğu için kopya çözülmez. Eski sürümlerin yazdığı değerler, `configurite rotate` bir kez çalışana kadar bağlı değildir; ondan sonra eski biçimdeki hiçbir değer okunamaz, `RejectUnboundValues` da böyle bir değeri açık bir iletiyle bildirir.

Geriye kalan: **aynı** anahtarın ve ortamın eski bir değeri, bir sonraki rotasyona kadar geri konabilir.

#### A3: Saldırgan satırları ya da bütün veritabanını değiştirir

⚠️ **Kısmi**. Anahtarı `RequireEncryptedKeys` içinde olan bir sır, düz metinle değiştirilemez; bu özellikle bağlantı dizeleri için önemlidir, yoksa saldırganın sunucusunu gösterebilirler. Düz değerlerin değişmesi, silinen satırlar ve dosyanın bütün olarak eski bir kopyası fark edilmez. Uygulamada yönetim paneli yoksa dosyaya ve klasörüne yalnız okuma izni verin ya da dağıtım sisteminizden gelen bir sağlama toplamıyla karşılaştırın; PostgreSQL'de uygulamaya yalnız okuyabilen bir rol verin.

#### A4: Uygulama çalışırken ana anahtar rotasyonu

✅ **Atomik**. Rotator salt + her şifreli satırı tek SQLite transaction'da günceller. Ortada çökme tam rollback yapar — uygulama kısmi durumu asla görmez. Yazma kilidi ilk okumadan önce alınır; kaydedilmekte olan değer kaybolmaz. Çalışan uygulamaların yeni anahtarı kullanması için yeniden başlatılması gerekir. PostgreSQL için henüz rotasyon aracı yok.

#### A5: Denetim günlüğü tahrifi

❌ **Açık**. Veritabanına yazabilen saldırgan denetim günlüğünü düzenleyebilir veya kesebilir; CLI ile yapılan değişiklikler ise hiç kaydedilmez. Bunu belgeliyoruz; yüksek-güvence ortamlar için harici append-only log'a (örn. syslog/SIEM'e fan-out yapan `IConfiguriteAuditLog` decorator) gönderin.

#### A6: Saldırgan yayın hattına girer

⚠️ **Kısmi**. Üçüncü parti action'lar tek tek baktığımız commit'lere sabitlidir; etiketin taşınması çalışan kodu değiştirmez. Paketler `packages.lock.json` içindeki özetlerle karşılaştırılır. Derleyen ve test eden iş yayın yapamaz; yayın bir insanın onayını bekler ve bir saatte geçersizleşen bir anahtar kullanır. Her paketin bir SBOM'u ve hangi depodan, commit'ten ve iş akışından çıktığını söyleyen imzalı bir belgesi vardır; başka yerde derlenmiş bir paket, denetleyen birine bizimmiş gibi gösterilemez. Bakımcının GitHub hesabını ele geçiren biri yine de kendi yayınını onaylayabilir ve o yayının belgesi de geçerli olur.

## Operasyonel rehber

### Ana anahtar yönetimi

| ❌ Yapma | ✅ Yap |
|---|---|
| Anahtarı Docker imajına göm. | Runtime env üzerinden enjekte et veya `chmod 600` ile anahtar dosyası mount et. |
| `~/.configurite/master.key`'i Git'e commit'le. | Repo dışında sakla; gizli yöneticisi üzerinden senkronize et. |
| Aynı anahtarı ortamlar arasında yeniden kullan. | Ortam başına bir anahtar; TLS sertifikalarıyla aynı tempoda rotasyona sok. |
| Kısa veya hatırlanabilir anahtarlar kullan. | ≥ 32 karakter rastgele (`openssl rand -base64 24`). |

### Yedekleme & geri yükleme

Yedekteki değerler şifreli kalır. Uygulama çalışırken yalnız `.db` dosyasını kopyalamayın, son değişiklikler hâlâ `-wal` dosyasında olabilir. `sqlite3 appsettings.db ".backup 'backup.db'"` kullanın ya da önce uygulamayı durdurun. Yeni bir makinede geri yüklemek için ana anahtar da gerekir. **Kurtarma prosedürünü belgele** — anahtarı kaybetmek veriyi kaybetmekle eşdeğerdir.

### Günlük temizliği

Günlük altyapısına çözülmüş değer yazılmamalıdır. Sağlayıcı düz değerleri günlüğe yazmaz; kendi kodunuzda `IConfiguration["ConnectionStrings:Default"]` değerini yazdırırsanız bu sizin sorumluluğunuzdadır.

### Üretim kontrol listesi

- [ ] Ana anahtar bir gizli depo (Vault/KMS/Keychain) tarafından yönetiliyor, host env var değil.
- [ ] `Configurite.AdminUI` `RequireAuthorization` ardına monte edilmiş (rol bazlı).
- [ ] Yükseltmeden sonra `configurite rotate` çalıştırıldı ve `RejectUnboundValues` açık.
- [ ] `RequireEncryptedKeys` bütün sırları içeriyor.
- [ ] Veritabanına yalnız yapılandırmayı değiştiren kişi ve servisler yazabiliyor. Yönetim panelini barındırmıyorsa uygulama yalnız okuyor.
- [ ] PostgreSQL bağlantıları `SSL Mode=VerifyFull` kullanıyor.
- [ ] Denetim günlüğü saklama politikası tanımlandı.
- [ ] Ana anahtar rotasyon temposu belgelendi (≤ 90 gün öneriliyor).
- [ ] Yedekler tam restore + decrypt provası ile test edildi.
- [ ] CI pipeline `dotnet list package --vulnerable` çalıştırıyor.

## Güvenlik açığı bildirme

Lütfen depodaki GitHub Security Advisories'i kullanın. Koordineli açıklama penceresi: bildirim onayından itibaren 90 gün.

## Değişiklik kaydı

| Sürüm | Tarih | Değişiklik |
|---|---|---|
| 8.0.1 / 9.0.1 / 10.0.1 | 2026-05 | Atomik anahtar rotasyonu ve denetim günlüğüyle ilk genel sürüm (günlük yalnız eklenebilir değildir). |
| 8.1 / 9.1 / 10.1 / 11.1 | 2027-01 | Yönetim paneli formları antiforgery belirteci ister (CSRF). Genel bir anahtarı güncellemek artık eski değeri veritabanında bırakmaz; mevcut yinelenen satırlar yükseltmede silinir. Değer gösterme denetlenir. CLI anahtarları dosyadan veya standart girdiden okur. Ortam bazlı dışa aktarma, yol ayırıcı içeren ortam adlarını reddeder. CodeQL ve Dependabot, paket kilit dosyaları, sabitlenmiş CI action'ları, kısa ömürlü NuGet anahtarları, SBOM ve imzalı köken belgesi. Şifreli değerler anahtarına ve ortamına bağlanır (`v2:` biçimi), 600 000 PBKDF2 iterasyonu kullanır ve `RequireEncryptedKeys` ile zorunlu kılınabilir. Eski sürümler yeni biçimi okuyamaz. |

Bağımsız bir tarafın yaptığı tam güvenlik incelemesi **henüz** yok. Yapıldığında burada yayınlanacak.
