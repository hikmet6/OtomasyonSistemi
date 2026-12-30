# 01 – Mal kabul ve uyuşmazlık

Status: ready-for-human
Blocked by: T1-05, T1-10, T1-11

## Kapsam

- Gelenler & Mal Kabul ekranı: `MK-000123`; tedarikçi, fatura/irsaliye no, tarih. Durum "Geldi – kontrol bekliyor".
- Satır: ürün (tara/ara; yoksa hızlı yeni kart), belgedeki miktar, sayılan, hasarlı, muhafaza, isteğe bağlı alış fiyatı.
- Kontrol tamamlanınca sağlam miktar Gelenler'e, hasarlı Hasarlı'ya girer (tedarikçili yeni parti). Giriş Tarihi, kontrolün bittiği gün değil malın geldiği gündür.
- Alış fiyatı sonradan: boş fiyat bir kez doldurulur; Yönetici fiyatı her zaman değiştirebilir. Her yazmada kim ve ne zaman, değişiklikte eski değer tutulur.
- İade edilecek mal Hasarlı (ya da Gelenler) alanında bekler; tedarikçiye verildiği gün "iade edildi" işaretlenir.
- Mal kabulsüz hızlı "Alış girişi" yetkili kullanıcı için kalır.
- Uyuşmazlık (eksik/fazla/hasarlı): sorumlu onaylar ya da tedarikçiye iade eder. Uyuşmazlıklar listesi ve raporu.
- Stok Durumu'na "Kontrolde" kolonu (Çelişki 1).
- T1-15 devri: "fiyat maliyet midir" kuralı tek yere (`Inventory.Contracts`) alınır; mal kabul fiyatı yalnız maliyet izniyle görünür.

## Kabul ölçütleri

- Kontrol tamamlanmadan stok değişmez.
- Miktar eşitse belge doğrudan raflamaya geçer; eksikse uyuşmazlık açılır ve stokta sayılan miktar olur.
- Uyuşmazlığı kapanmamış belge kapanmaz; tedarikçiye iade, mal verildiği gün stoktan izli bir hareketle düşer (karar anında değil).
- Partinin Giriş Tarihi malın geldiği gündür; kontrol ertesi gün bitse de değişmez.
- Boş fiyatı ikinci kez doldurmayı yalnız Yönetici (değişiklik olarak) yapabilir; eski değer, kişi ve zaman görünür; stok hareketi güncellenmez.
- Aynı kontrol iki kez gönderilse stok bir kez girer.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S1 (sahip): Giriş Tarihi malın geldiği gün.
- S2 (sahip): boş alış fiyatı sonradan bir kez doldurulabilir; Yönetici her zaman değiştirebilir.
- S3: iade edilecek mal tedarikçiye verildiği güne kadar bekler, o gün stoktan düşer.
- S4: hızlı "Alış girişi" yetkiliye açık kalır.
- S5: sayan kişi belgedeki miktarı görür.
- Çelişki 1, 9: "Kontrolde" açık mal kabul belgelerinden hesaplanır; Uyuşmazlıklar raporu bu iştedir.
- Tasarım kısıtı (brief için, burada tasarlanmaz): fiyat doldurma ve değiştirme bir düzeltme kaydıdır; stok defteri (hareketler) değiştirilemez kalır.

## Comments

**2026-12-22 — 01 uygulandı.** Kod tamam ve tarayıcı kabulü `cfbd455` üzerinde yapıldı (F-2…F-11; yönetici hesabıyla). Tarayıcıda denenmeyenler: Depo Personeli hesabı ve Excel dosyaları (entegrasyon testleri kapsar), 50'den fazla kayıtta "Liste değişti" çubuğu (bu ekranda testi yok) ve son rötuşun ekranları. Kalan: sahibin iPhone'da kamerayla ürün okutarak gerçek bir teslimat sayımı. Ekranların otomatik testi yoktur. Commit'ler: uygulama `6c7487f..ab5bbb4` (8), düzeltme turu `ab5bbb4..cfbd455` (6), son rötuş `cfbd455..2829e71` (3). Testler (`2829e71`): 3027 toplam, 3015 geçer, 12 skipped, 0 başarısız, sıfır uyarı. Karar kaydı: ADR 0015; terimler `GLOSSARY.md`. Göçler: Inventory `AddBatchCostCorrections`, `AddReceiving`; Reporting `AddCostCorrectionViews`, `AddReceivingViews`.

- **Ekranlar.** "Gelenler & Mal Kabul" (`/mal-kabul`, ayrıntı `/mal-kabul/{id}`) ve "Uyuşmazlıklar" (`/uyusmazliklar`); Liste / Ayrıntılı Liste ve Excel; Stok Durumu'nda Kontrolde; Stok Durumu Ayrıntılı, Hareket ayrıntısı ve mal kabul ayrıntısında parti fiyatı penceresi; Bekleyen İşler'de "Kontrol bekleyen mal kabul" ve "Açık uyuşmazlık".
- **Brief kuralları (K1–K16) uygulandı.** Özet: kontrol bitmeden stok değişmez; kontrol tek hareket ve iki kez gönderimde bir kez; Giriş Tarihi geliş günü; tutulan mal Hasarlı'da belgeye bağlı; uyuşmazlık kararları, geri alma ve iptal belge ekranından; alış maliyeti temel birim başına ve düzeltme kaydıyla. İzinler `Inventory.Receiving.View/Perform/Approve/Export` ve `Inventory.Cost.Change` (yalnız Yönetici); canlı konu `Receiving = 7`.
- **Son rötuş davranışı.** Başlık ("Bilgileri düzenle") okunan sürümü taşır, eskiyse 409. Satır formunda "Sayılan sağlam" doluyken boş "Sayılan hasarlı" 0 sayılır.
- **Kapsam metninden farklar.** İade edilecek mal yalnız Hasarlı'da bekler, Gelenler'de değil (Gelenler satılabilir). Fazla mal da stoğa girer ama onaya kadar Hasarlı'da tutulur.
- **Kabul edilen sapmalar.** Maliyet erişimi partinin stoğa girdiği lokasyonlardan biriyle; `BatchCostCorrection` `IAuditable` değil; fazla uyuşmazlığı yalnız sağlam fazladır (hasarlı kısım ayrı kayıtta, çift sayım yok); `PendingReceipts` kart sütunlarını da taşır ve yalnız bakiyenin yanıtlayabildiği süzgeçler (raf, muhafaza, lot) bekleyenleri dışarıda bırakır; kalem listesi ve Excel'i fiyat taşımaz; `/receipts/summary` iki sayacı da döner, ekran izne göre gösterir; kontrol bekleyen belge de geri alma gerekçeleriyle iptal edilir; eksik için "İade edilecek" 400; "Yeni kart" kaydedilen kartı satıra seçer ve aranan kodu Tam koda önerir.
- **Bırakılanlar.**
  - Kontrolden önce aynı ürün ve lotun iki satırı varken yanlış fiyat doğrudan düzeltilemez: fiyat önce boşaltılır (lotun bütün satırlarında boşalır), sonra doğrusu yazılır (inceleme N-3; 2026-12-30).
  - Belgede zaten satırı olan ürünü okutmak o satıra atlamaz; "N. satırda var" iletisi çıkar, satır elle açılır (platform M-6; telefonda denenecek yeni bir akış).
  - Boş fiyat API'de "dokunma" demektir; kontrolden önce fiyatı boşaltmak için form `ClearPrice` gönderir (2026-12-30'dan beri, ADR 0015).
  - Mal kabulde koli gibi ek birimle giriş yok (temel birim).
  - Fiyat düzeltmesi ile aynı partiye giren mal arasındaki küçük yarış kabul edildi (ADR 0015).
- **Sahibe.** Geri dönüşsüz yeni soru yok. Değiştirilebilir seçimler: fazla mal onaya kadar satışa kapalı; karar kaydın tamamı için; yalnız temel birim; sorumlu Şube Sorumlusu.

**2026-12-22 — 02'den not.** "Raflandı" mal kabulde saklanmaz, türetilir (`ShelvingState`): `ShelvedAt` alanı eklenmedi. Belgenin malı Gelenler'den satışla ya da başka yoldan çıkınca da "Raflandı" görünür.
