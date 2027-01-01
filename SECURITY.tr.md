# Güvenlik Politikası

[English](SECURITY.md) | **Türkçe**

## Desteklenen sürümler

| Hat | Durum |
|---|---|
| `Configurite 11.x` (`net11.0`) | ✅ Etkin |
| `Configurite 10.x` (`net10.0`) | ✅ Etkin (LTS) |
| `Configurite 9.x` (`net9.0`) | ⚠️ Yalnız Configurite düzeltmeleri — .NET 9'un Microsoft desteği 2026-11-10'da bitti |
| `Configurite 8.x` (`net8.0`) | ⚠️ Yalnız Configurite düzeltmeleri — .NET 8'in Microsoft desteği 2026-11-10'da bitti |
| Daha eski | ❌ Desteklenmiyor |

8.x ve 9.x hatları Configurite düzeltmelerini almaya devam eder; ancak altlarındaki .NET sürümü artık Microsoft'tan güvenlik yaması almıyor. .NET 10 veya 11'e geçişi planlayın.

## Güvenlik açığı bildirme

**Güvenlik açıkları için lütfen herkese açık GitHub issue AÇMAYIN.**

Bunun yerine bu depodaki **GitHub Security Advisories** bölümünü kullanın:

1. **Security** sekmesine gidin.
2. **Report a vulnerability** düğmesine tıklayın.
3. Formu doldurun. Bildirim bize özel olarak ulaşır.

Bekleyebilecekleriniz:

- **72 saat** içinde alındı yanıtı.
- Yanıttan itibaren en fazla **90 günlük** koordineli açıklama süresi.
- Düzeltme yayınlandığında adınızla teşekkür; istemezseniz adınız anılmaz.

## Bir sürümü doğrulama

Güncel yayın hattıyla çıkan sürümlerin
[GitHub Release](https://github.com/hacioguz/Configurite/releases) sayfasında iki ek bulunur:

- **SBOM** (`Configurite.11.1.0.cdx.json`): paketin içindeki ve arkasındaki bütün paketler, kesin
  sürümleriyle, CycloneDX biçiminde. Bir bağımlılıkta açık duyurulduğunda etkilenip etkilenmediğinizi
  buradan görürsünüz. Tarama araçlarının çoğu okuyabilir. Bağımlılıkların lisansları yazmaz.
- **Köken belgesi**: dosyanın hangi depodan, commit'ten ve iş akışından çıktığını söyleyen imzalı belge.

İndirdiğiniz dosyayı [GitHub CLI](https://cli.github.com/) ile doğrulayın:

```bash
gh attestation verify Configurite.11.1.0.nupkg --repo hacioguz/Configurite --signer-workflow hacioguz/Configurite/.github/workflows/release.yml
```

GitHub Release'teki dosyayı kullanın. nuget.org her pakete kendi imzasını ekler ve dosya değişir; bu
yüzden oradan indirilen aynı paket belgeyle eşleşmez.

SBOM, ait olduğu paketin SHA-256 özetini taşır ve aynı belgenin kapsamındadır. İçindeki sürümler bizim
derleyip test ettiklerimizdir. Kütüphanelerde sizin projeniz daha yenilerini seçebilir.

## Daha fazlası

Configurite'ın güvenlik mimarisi, tehdit modeli ve işletim önerileri için
[`docs/tr/security.md`](docs/tr/security.md) sayfasına bakın.
