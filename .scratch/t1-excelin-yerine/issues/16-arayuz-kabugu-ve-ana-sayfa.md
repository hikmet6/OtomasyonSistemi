# 16 – Arayüz kabuğu ve ana sayfa

Status: needs-triage
Blocked by: 02

## Kapsam

- MudBlazor ile kabuk (Otomasyon.Web.Ui içinde): üst çubukta global arama + kamera, lokasyon seçici, bildirim zili, kullanıcı menüsü.
- DIA'dan uyarlanmış ana sayfa: yetkiye ve kanala göre süzülen kutucuk grupları (Stok, Depo İşlemleri, Müşteri, Tanımlar/Sistem); Favori Ekranlar ve Favori Raporlar panelleri (yıldızla eklenir).
- Mobilde alt çubuk (Ara / Tara / Görevler / Menü) ve tek "Tara" butonu (zxing-wasm; raf QR'ı → raf içeriği, barkod veya iç kod → ürün).
- Her belge türü için Liste / Ayrıntılı Liste kalıbı.
- Türkçe kültür (tarih, sayı biçimi) ve PWA kurulumu.
- Sayfa açıkken bir API çağrısı 401 alırsa (oturum süresi doldu, kullanıcı pasife alındı, şifresi sıfırlandı) istemci girişe yönlenir. 01, girişe yönlendirmeyi yalnızca sayfa açılırken yapıyor; bu, API çağıran ilk sayfayla birlikte bir HttpClient işleyicisiyle eklenir.

## Kabul ölçütleri

- Yetkisi olmayan kutucuk görünmez; telefonda yalnızca Telefon kanalındaki izinler dikkate alınır.
- iPhone'da kamerayla tarama HTTPS üzerinde çalışır (manuel test; geliştirmede geçici HTTPS tüneli).

## Bağlam

ADR 0004 · GLOSSARY: Kanal

## Comments

**2026-12-01 — 16a uygulandı (kabuk ve kimlik/yetki ekranları).** MudBlazor 9.14.0; düzen, gezinme (yalnızca `permission` iddiası olan ekranlar), Giriş, Kullanıcılar, Roller & İzinler, Kişisel İzinler ve `tr-TR` kültürü eklendi; 401 işleyicisi (`SessionExpiryHandler`) `/api/auth/*` dışında 401 alınca oturumu düşürür. Kararlar: `/api/users` yanıtı `UserSummary.Roles` (id + ad) taşıyor (rol atama ekranı mevcut rolleri bilmek zorundaydı; entegrasyon testiyle eklendi). Sayfa yetkisi `[Authorize(Policy = "permission:<anahtar>")]` ile, `PermissionPolicyProvider` iddiaya bakar. Tipli istemci arayüzü `IIdentityAdminClient` Web.Ui içinde, HTTP uygulaması Web.Client içinde. Rol atama/seçme `GET /api/roles` (Identity.Roles.Manage) gerektirir; yalnızca Users.Manage olan kullanıcı rol listesini göremez. 16b: ana sayfa kutucukları, favoriler, kamera, mobil alt çubuk, PWA.

**2026-12-06 — 09'dan devralınanlar.** Tara düğmesi raf QR'ını `BinLabel.TryParse` ile tanır (önek `B:`), sonra `GET /api/bins/resolve?label=` ile rafı açar (Raf Sorgula, 08). Menüde "Tanımlar" altında "Raflar" (`/raflar`, `Inventory.Bins.View`) eklendi. Etiket yazdırma sayfası (`/raflar/etiket`) menüsüz `PrintLayout` kullanır.

**2026-12-08 — 11'den.**
- **Bekleyen İşler.** "Süresi dolan ayırma" sayısı `GET /api/reservations/summary?branchId=` cevabının `Expired` alanından okunur (`IReservationsClient.GetSummaryAsync`).
- **Ana sayfa.** Kutucuklar için rotalar: Stok Giriş `/stok-giris`, Stok Çıkış `/stok-cikis` (`?sekme=ayir` Müşteri için ayır sekmesini açar), Ayrılanlar `/ayrilanlar`, Hızlı İşlem `/hizli-islem`.
- **Üst çubuk.** Tara düğmesi Hızlı İşlem'in raf adımına bağlanabilir; raf kutusu `B:` etiketini Raf Sorgula gibi çözer (`BinInput`).
- **Lokasyon seçimi.** İşlem ekranları da `LocationPreference`'ı kullanıyor (yalnız İşlem erişimli lokasyonlar listelenir).

**2026-12-09 — 12'den.**
- **Bekleyen İşler.** `GET /api/counts/summary?branchId=` şunları döndürür:
  - `Open`: Sayılıyor ve Onay bekliyor durumundaki sayımlar.
  - `PendingApproval`: onay bekleyen sayımlar.
  - `Stale`: 24 saati geçen açık sayımlar.
  - `LocksEntry`: sayımın girişi de durdurup durdurmadığı (ayar).

  Onay bekleyen sayım rafı kilitli tutar; bu yüzden kutucuk bunu öne çıkarmalı.
- **Ana sayfa.** "Raf Sayımı" kutucuğu `/sayim`'a gider; Onay bekleyenler sekmesi yalnız `Counts.Approve` olana görünür. Sayım Farkları `/sayim/farklar`'dadır.
- **16b (kamera).** Raf kutusu (`BinPicker`) `B:LOKASYON:RAF` metnini zaten çözüyor; kamera düğmesi bu kutunun yanına konur. Raf Sayımı'ndaki "Başla" kutusu ile Sayım Farkları'ndaki raf süzgeci aynı bileşeni kullanır. Sayma ekranında ürün kutusu barkod okuyucunun Enter'ıyla çalışır (`ProductPicker`).

**2026-12-09 — 13'ten.** Menüde "Excel" grubu var, yalnız en az bir `*.Import` izni olana görünür; içinde "Excel İçe Aktar" (`/excel`, `?sablon=` ile şablon önceden seçilir). Ana sayfada Excel kutucuğu yok. Dosya seçimi `InputFile` ile yapılıyor (MudBlazor 9.14'te `MudFileUpload` + `ActivatorContent` derlenmedi). İndirme `IFileDownloader` arayüzünden (Web.Ui) geçer; tarayıcıda `wwwroot/js/download.js`. Masaüstü uygulaması kendi uyarlamasını yazar. Excel sayfası bilgisayar sayfasıdır; telefon önceliği yok.

**2026-12-15 — 14'ten.** Excel hub'ında "Açılış tarihi" alanı var (MudDatePicker; varsayılan bugün (İstanbul), gelecek tarih seçilemez, yardım metni "Giriş tarihi boş satırlara yazılır"). Alan adresteki `openingDate=yyyy-MM-dd` sorgusuyla da gelir; değişince deneme raporu silinir. Yeni menü öğesi yoktur (şablon "Excel İçe Aktar" altındadır) ve ana sayfada açılış kutucuğu yoktur.

**2026-12-16 — 15'ten.**
- **Sayfalar ve menü.** `NavMenu` "Stok" grubunda üç bağlantı var: Hareket Geçmişi (`/hareketler`, `Inventory.Movements.View`), Stok Durumu (`/stok-durumu`) ve Raf İçeriği (`/raf-icerigi`) (ikisi `Inventory.Stock.View`). Ana sayfada rapor kutucuğu yok.
- **Liste / Ayrıntılı.** Anahtar her sayfada yerel (`MudButtonGroup`) ve adreste **yok**; 16b ortak bileşene çıkarır ve adreste tutup tutmayacağına karar verir. Süzgeçler adreste: `/hareketler?urun=…&lokasyon=…`, `/stok-durumu?…`, `/raf-icerigi?raf=…`.
- **Favori Raporlar.** Rota ve başlıklar: "Hareket Geçmişi" `/hareketler`, "Stok Durumu" `/stok-durumu`, "Raf İçeriği" `/raf-icerigi`.
- **Tara akışı** bir rafı `/raf-icerigi?lokasyon=…&raf=…` ile bu rapora bağlayabilir (Raf Sorgula'ya bağlantı eklenmedi).
- **Ayrıntı.** Hareket ayrıntısı çekmece değil iletişim kutusudur (`ReverseMovementDialog` ile birlikte).
- **Metinler.** Sunucu yazdığı metinleri `Inventory.Contracts`'taki `MovementTexts` ile üretir; Web.Ui'de yalnız ekrana özel `ReportTexts` vardır.
