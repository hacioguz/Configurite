# Configurite'a katkı

[English](CONTRIBUTING.md) | **Türkçe**

İlginiz için teşekkürler. Configurite küçük bir proje; katkıdan beklediğimiz, onu daha iyi yapması ve gereksiz yere karmaşıklaştırmaması.

## Hızlı başlangıç

```bash
git clone https://github.com/hacioguz/configurite.git
cd configurite
dotnet build Configurite.slnx
dotnet test tests/Configurite.Tests/Configurite.Tests.csproj
```

.NET 8, 9, 10 ve 11 SDK'larının kurulu olması gerekir; tam sürüm `global.json` içinde yazar.

## Kod beklentileri

- Her public/internal tip ve üyede **iki dilli XML açıklaması**:
  ```csharp
  /// <summary>
  /// EN: One-line English description.
  /// TR: Tek satırlık Türkçe açıklama.
  /// </summary>
  ```
- `dotnet format Configurite.slnx --verify-no-changes --severity warn` temiz geçmeli.
- Yeni davranışa yeni test. Testler net8/9/10/11 üzerinde çalışır, hiçbirini bozmayın.
- PostgreSQL testleri, `CONFIGURITE_TEST_POSTGRES` şema oluşturabildiğiniz bir sunucunun bağlantı dizesini içermiyorsa atlanır. CI bunları PostgreSQL 17 ile çalıştırır.
- Conventional commits (`feat:`, `fix:`, `docs:`, `perf:` vb.).

`README.md` NuGet paketlerine de girer. nuget.org HTML'i düz metin gösterir, göreli bağlantıları siler; orada Markdown ve tam adres kullanın.

Dokümanların İngilizcesi ve Türkçesi ayrı dosyalardadır. Birini değiştirirken diğerini de güncelleyin. Görseller `docs/images/` altında, dil başına ayrı SVG olarak durur (`ad.en.svg`, `ad.tr.svg`).

## Sürümleme

Paketin ana sürümü .NET hedefini yansıtır. Ayrıntısı [`docs/tr/versioning.md`](docs/tr/versioning.md) sayfasında. Pull request'lerde sürüm artırmayın; sürümler etiketle çıkar.

## Pull request'ler

1. Fork'layın, `main` üzerinden dal açın.
2. Testleri yerelde çalıştırın (`dotnet test --framework net8.0` vb.).
3. Pull request'i `main`'e açın. CI, 3 işletim sistemi × 4 hedefte çalışır.
4. Şablondaki güvenlik sorularını yanıtlayın. Sorular [`docs/tr/security.md`](docs/tr/security.md) içindeki tehdit modelini izler.
5. Bir onay ve yeşil CI → birleştirme.

## Fork'layıp kendi yayınınızı kurmak

Fork'unuzda CI, Pages ve sürüm yayını çalışsın istiyorsanız iki kurulumu bir kez elle yapmanız gerekir; GitHub'ın `GITHUB_TOKEN`'ı bunlara yetmez.

### 1. GitHub Pages (doküman sitesi)

```bash
# A) Arayüzden: Settings → Pages → Source: "GitHub Actions"
# B) Komut satırından (Pages kaydını oluşturur, yalnız A yetmez):
gh api repos/<kullanici-adiniz>/<deponuz>/pages -X POST -F build_type=workflow
```

B adımı yapılmazsa `pages.yml`, `Get Pages site failed: Not Found` hatası verir.

### 2. NuGet yayını (sürüm iş akışı)

Depoda NuGet API anahtarı saklanmaz. `release.yml`, GitHub kimliğini nuget.org'a kanıtlar ve bir saat geçerli bir anahtar alır ([trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)).

![Etiket derlemeyi başlatır, derleme SBOM'ları yazar; bir kişi onaylar; yayın işi köken belgesini imzalar, bir saatlik anahtar alır ve paketler yayınlanır](docs/images/release-pipeline.tr.svg)

*Derleme işi yayın yapamaz; yayın da onayınız olmadan başlamaz.*

1. **GitHub**: Settings → Environments → New environment → `nuget`. *Required reviewers* altına kendinizi ekleyin, *Deployment branches and tags* altında yalnız `v*` etiket desenine izin verin.
2. **nuget.org**: kullanıcı adınız → Trusted Publishing → yeni bir kural ekleyin: GitHub sahibi ve deponuz, iş akışı dosyası `release.yml`, ortam `nuget`.
3. **GitHub**: Settings → Secrets and variables → Actions → Variables → `NUGET_USER` = kuralı oluşturan nuget.org kullanıcı adı (e-posta adresi değil).

Bundan sonra her sürüm, nuget.org'a gitmeden önce onayınızı bekler. `NUGET_USER` yoksa paketler yine üretilir, ama nuget.org'a gönderim `::warning::` ile atlanır.

### 3. SBOM ve köken belgesi

Ayar gerekmez. `scripts/pack-all.sh`, `scripts/make-sbom.py` betiğini çağırır; betik her paketin yanına `packages.lock.json` dosyasından bir SBOM yazar. CLI bağımlılıklarını kendi içinde taşıdığı için orada listeyi paketin içeriğiyle de karşılaştırır, fark görürse durur. Python 3.9 ve üstü yeterli.

Onayınızdan sonra yayın işi, bütün paketler ve SBOM'lar için tek bir köken belgesi imzalar. İmza atılamazsa hiçbir paket gönderilmez. İmza, içinde depo adı, commit ve iş akışıyla birlikte herkese açık Sigstore günlüğüne yazılır. Doğrulama adımları [`SECURITY.tr.md`](SECURITY.tr.md#bir-sürümü-doğrulama) sayfasında.

## Sürüm kontrol listesi

Bakımcılar için. Her sürümde bir issue'ya kopyalayın. Örnekler dört hattın birlikte çıktığı 5.0 içindir.

**Etiketten önce**

- [ ] Etiketleyeceğiniz commit'te CI yeşil, PostgreSQL işi dahil. Yayın iş akışı o testleri çalıştırmaz.
- [ ] Açık CodeQL, Dependabot veya sır taraması uyarısı yok; varsa neden bekleyebileceği yazılı.
- [ ] Birleştirilen pull request'lerdeki güvenlik soruları sonuca bağlandı.
- [ ] `docs/tr/security.md` ve `docs/en/security.md` kodla uyuşuyor: tehdit modeli, değişiklik tablosu, inceleme tarihi.
- [ ] `SECURITY.tr.md` ve `SECURITY.md` içindeki desteklenen sürümler doğru.
- [ ] Sürüm notları neyin bozulduğunu, yükseltirken ne yapılacağını ve hangi güvenlik düzeltmelerinin geldiğini söylüyor. Elle yazdığınız not (`docs/release-notes/v5.0.md`) otomatik notun yerine geçer; doğrulama komutunu içine koyun.
- [ ] `scripts/pack-all.sh --minor 5 --patch 0` 16 paket ve 16 SBOM üretiyor.

**Etiket**

Bütün hatlar birlikte çıkarken ilk sayı dikkate alınmaz: `v11.5.0` etiketi 8.5.0, 9.5.0 ve 10.5.0 paketlerini de üretir. Tek hat için sonek ekleyin, örneğin `v8.5.1-net8`.

```bash
git tag v11.5.0 <commit>
```

```bash
git push origin v11.5.0
```

**Onay vermeden önce**

- [ ] Bu yayını siz başlattınız; çalışmada beklediğiniz etiket ve commit görünüyor.
- [ ] Test ve paketleme işi yeşil. `release` çıktısındaki sürümler, paket sayısı ve SBOM'lar doğru.

**Yayından sonra**

- [ ] GitHub Release'ten indirilen bir dosyada `gh attestation verify` başarılı ([nasıl yapılır](SECURITY.tr.md#bir-sürümü-doğrulama)).
- [ ] Yeni CLI nuget.org'dan kuruluyor ve önceki sürümün yazdığı bir veritabanını okuyor.
- [ ] Sürüm bir açığı kapatıyorsa GitHub Security Advisory, düzeltilen sürümlerle birlikte yayınlandı.

**Bir şey ters giderse**

- Gönderim yarıda kaldıysa *Re-run all jobs* değil, *Re-run failed jobs* seçin. Baştan çalıştırmak yeni dosyalar üretir, nuget.org ise elindekileri korur; GitHub Release artık onlarla eşleşmez.
- Hatalı bir paket çıktıysa nuget.org onu değiştirmenize veya silmenize izin vermez. Paketi listeden kaldırın (unlist), sorunu düzeltip yeni bir yama sürümü çıkarın. Etiketi taşımayın.

## Bağımlılıklar ve kilit dosyaları

Her projede, dolaylı olanlar dahil bütün paketleri içerik özetiyle sabitleyen bir `packages.lock.json` bulunur. CI `--locked-mode` ile geri yükler, fark görürse durur. Paket sürümü değiştirdikten sonra `dotnet restore Configurite.slnx` çalıştırın ve değişen kilit dosyalarını commit'leyin.

GitHub action'ları tam commit SHA'sına sabitlidir, sürümü yanındaki yorumda yazar. Güncellerken ikisini de değiştirin; CI yalnız etikete sabitlenmiş action'ı reddeder.

## Güvenlik denetimleri

| Denetim | Nerede | Ne zaman |
|---|---|---|
| Paketlerdeki bilinen açıklar | `ci.yml` | her push ve pull request |
| Koddaki ve iş akışlarındaki güvenlik açıkları (CodeQL) | `codeql.yml` | her push ve pull request, ayrıca haftalık |
| Paket ve action güncellemeleri (Dependabot) | `dependabot.yml` | haftalık; güvenlik güncellemeleri hemen |
| Sızan anahtar ve parolalar (sır taraması) | depo ayarları | her push |

Dependabot, `Microsoft.*` ve `Npgsql` için yeni ana sürüm önermez; bunlar hedef framework'ü izler. `ci.yml` içindeki PostgreSQL imajını da güncellemez, onu elle değiştirin.

Üç şey depo ayarlarından, Settings → Advanced Security altından yönetilir:

1. **Dependabot alerts** ve **Dependabot security updates** açılır.
2. **Secret Protection** ve içindeki **Push protection** açılır; bilinen türde bir anahtar içeren push'u durdurur.
3. CodeQL **default setup** *kapalı* kalır, yoksa GitHub `codeql.yml` sonuçlarını reddeder.

Gerçek bir anahtar bir kez push edildiyse önce anahtarı değiştirin. Geçmişten silmek onu yeniden gizli yapmaz.

## Hata bildirme

**GitHub Issues** kullanın. Şablon temel bilgileri sorar: yeniden üretme adımları, beklenen ve gerçekleşen davranış, ortam.

## Güvenlik açığı bildirme

[`SECURITY.tr.md`](SECURITY.tr.md) sayfasına bakın. **Güvenlik konularında herkese açık issue açmayın.**

## Davranış kuralları

Nazik olun, iyi niyet varsayın, kişiyi değil fikri tartışın. Varsayılan olarak [Contributor Covenant](https://www.contributor-covenant.org/) geçerlidir; topluluk büyüdüğünde ayrı bir `CODE_OF_CONDUCT.md` eklenecek.
