<!--
  EN: Thanks for the contribution! A few quick boxes to tick. Bilingual doc comments, the format
      check and the test matrix have to be in order before this can be merged.
  TR: Katkınız için teşekkürler! İşaretlenecek birkaç kutu var. Birleştirmeden önce iki dilli
      açıklamalar, biçim denetimi ve bütün hedeflerdeki testler tamam olmalı.
-->

## What's in this PR / Bu PR'da ne var

<!--
  EN: One-paragraph summary. Link any related issue: "Fixes #123".
  TR: Bir paragraflık özet. İlgili issue varsa bağlayın: "Fixes #123" (GitHub bu İngilizce kalıbı tanır).
-->

## Type of change / Değişikliğin türü

- [ ] Bug fix / Hata düzeltmesi
- [ ] New feature (non-breaking) / Yeni özellik (mevcut kullanımı bozmaz)
- [ ] Breaking change / Mevcut kullanımı bozan değişiklik
- [ ] Documentation only / Yalnız doküman
- [ ] CI / build / packaging — CI, derleme veya paketleme

## Affected package(s) / Etkilenen paketler

- [ ] Configurite (provider / sağlayıcı)
- [ ] Configurite.Cli
- [ ] Configurite.AdminUI
- [ ] Configurite.Postgres

## Checklist / Kontrol listesi

- [ ] Tests added or updated, passing on **all four TFMs** (`net8.0`, `net9.0`, `net10.0`, `net11.0`)
  - Testler eklendi veya güncellendi, **dört hedefte de** geçiyor
- [ ] `dotnet format Configurite.slnx --verify-no-changes --severity warn` is clean
  - Biçim denetimi temiz
- [ ] New public/internal members carry **bilingual** XML doc comments (`EN:` + `TR:`)
  - Yeni public/internal üyelerde **iki dilli** XML açıklaması var
- [ ] No version bumps (releases are tag-driven)
  - Sürüm numarası artırılmadı (sürümler etiketle çıkar)

## Security / Güvenlik

<!--
  EN: Found a vulnerability that isn't public yet? Don't describe it here, see SECURITY.md.
      Tick what applies and answer its question below. If nothing applies, tick only the first box.
  TR: Henüz duyurulmamış bir açık mı buldunuz? Burada anlatmayın, SECURITY.tr.md'ye bakın.
      Uyanları işaretleyip sorusunu altta yanıtlayın. Hiçbiri uymuyorsa yalnız ilk kutuyu işaretleyin.
-->

- [ ] **None of these / Hiçbiri**
- [ ] **Encryption, keys or the stored format / Şifreleme, anahtarlar veya saklama biçimi**
  - Can existing databases still be read, and can older releases read new values?
  - Mevcut veritabanları okunabiliyor mu, eski sürümler yeni değerleri okuyabiliyor mu?
- [ ] **Code that handles secrets / Sırlara dokunan kod**
  - Could a value or the master key reach a log, an error message, a URL or the process list?
  - Bir değer ya da ana anahtar günlüğe, hata mesajına, adrese veya işlem listesine düşebilir mi?
- [ ] **Admin panel / Yönetim paneli**
  - Do writes require an antiforgery token, is output HTML-encoded, and are changes and reveals audited?
  - Yazmalar antiforgery belirteci istiyor mu, çıktı HTML olarak kodlanıyor mu, değişiklik ve gösterimler denetleniyor mu?
- [ ] **Input from outside (SQL, file paths, imports) / Dışarıdan gelen girdi (SQL, dosya yolu, içe aktarma)**
  - Is SQL parameterized, are paths checked, and is there a test with hostile input?
  - SQL parametreli mi, yollar denetleniyor mu, kötü niyetli girdiyle bir test var mı?
- [ ] **New dependency or GitHub Action / Yeni bağımlılık veya GitHub action'ı**
  - Why is it needed, and what is its license? Lock files updated, action pinned to a commit?
  - Neden gerekli, lisansı ne? Kilit dosyaları güncellendi mi, action commit'e sabit mi?
- [ ] **Workflow permissions or the release pipeline / İş akışı yetkileri veya yayın hattı**
  - Which job gains which permission, and why?
  - Hangi iş hangi yetkiyi kazanıyor, neden?
- [ ] **The threat model changes / Tehdit modeli değişiyor**
  - Are `docs/en/security.md` and `docs/tr/security.md` updated?
  - `docs/en/security.md` ve `docs/tr/security.md` güncellendi mi?

<!-- Answers / Yanıtlar: -->

<!-- Anything else the reviewer should know? / İnceleyenin bilmesi gereken başka bir şey var mı? -->
