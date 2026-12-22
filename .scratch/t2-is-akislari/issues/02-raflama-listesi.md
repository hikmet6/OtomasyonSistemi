# 02 – Raflama listesi

Status: ready-for-human
Blocked by: 01

## Kapsam

- Tamamlanan mal kabulden ve Gelenler'deki maldan raflama listesi; öneri, ürünün o lokasyonda zaten durduğu raflar.
- Çalışan rafı ve miktarı değiştirir; telefonda raf QR → ürün → adet; A4 çıktı, raf koduna göre sıralı.
- Liste ekranı; bütün satırlar raflanınca mal kabul "Raflandı" olur.
- "Depoya gönder" düğmesi 06'da bağlanır.

## Kabul ölçütleri

- [x] Önerilen ve gerçekleşen raf/miktar ayrı saklanır.
- [x] Kilitli (sayımdaki) rafa raflama yapılamaz; öneri onu atlar.
- [x] Gelenler'de kalan miktar listede açık görünür ve Bekleyen İşler'de "raflanacak" sayılır.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S6: kısmi raflama olur, kalan Gelenler'de listede açık durur.

## Comments

**2026-12-22 — 01'den devir.**
- Raflama listesinin girdisi: "Kontrol tamamlandı" durumundaki mal kabullerin **Gelenler**'deki malı (partinin kaynak belgesi mal kabuldür). Onaylanan fazla mal sonradan Gelenler'e `ReceiptRelease` ile, aynı partide ve belgeye bağlı olmadan gelir. **Tutulan mal** Hasarlı'dadır ve raflanamaz.
- "Raflandı" mal kabulde ayrı bir alandır (`ShelvedAt`); durum (`Status`) ve kapanış (`ClosedAt`) değişmez. 01 bu alanı eklemedi. Farksız belge raflanmadan kapanır.
- Bekleyen İşler'e "raflanacak" sayacı bu iştedir; "Depoya gönder" 06'da bağlanır.
- Raflanmış belge iptal edilemez: mal Gelenler'den çıkınca kontrol hareketinin tersi motorca "yetersiz stok" ile reddedilir.
- `Batches` üzerinde kaynak belge indeksi 01'de yok (inceleme engine M-5); mal kabul ayrıntısı partileri bu alandan okur. İndeks bu işin göçüyle gelir.

**2026-12-22 — 02 uygulandı.** Kod tamam; tarayıcı kabulü `93af96e` üzerinde yönetici hesabıyla yapıldı: başka lokasyon hatırlanırken belgeden açılan form belgenin lokasyonunda açıldı; çift tık tek liste; 375 px'te kısmi ve farklı rafa raflama; sayımdaki raf Türkçe iletiyle reddedildi ve "kullanılamaz" göründü; geri alma listeyi açtı; kalan stoktan çıkılınca liste "Gelenler'de mal kalmadı" ile kapandı; ikinci sekme ve mal kabul sayfası ("Raflandı") yenilemesiz değişti; gerekçeyle kapatma; yazdırma görünümü. Son rötuş `0626f0b` üzerinde yeniden bakıldı: telefonda alt alta satırlar, sayımı biten rafın yeniden okutulması, geri alınca mal kabul listesindeki "Raflandı"nın yenilemesiz kalkması. Denenmeyenler: Raf Taşı ve Muhafaza Değiştir'de aynı rafı yeniden okutma, Excel dosyaları, Depo Personeli hesabı, kamerayla gerçek barkod okutma. Ekranların otomatik testi yoktur. Kalan: sahibin iPhone kamerasıyla gerçek rafta raf ve ürün okutması. Commit'ler: `60be883..93af96e` (10: uygulama ve düzeltme turu), son rötuş `93af96e..0626f0b`. Testler (`93af96e`): 3114 toplam, 3102 geçer, 12 skipped, 0 başarısız, sıfır uyarı; son rötuş: (`0626f0b`) 3117 toplam, 3105 geçer, 12 skipped, 0 başarısız. Terimler `GLOSSARY.md`; yeni ADR yok (ADR 0009 deseni). Göçler: Inventory `AddPutaway`, Reporting `AddPutawayDocumentView`.

- **Ekranlar.** "Raflama Listeleri" (`/raflama`, yeni liste `/raflama/yeni`, ayrıntı `/raflama/{id}`); Liste / Ayrıntılı Liste ve Excel; telefonda raf → ürün → adet; "Yazdır" (önerilen raf koduna göre); mal kabulde "Raflandı" rozeti ve "Raflama listesi oluştur"; Bekleyen İşler'de "Raflanacak".
- **Sonrasını bağlayan kararlar.** Liste stok yazmaz, ayırmaz, kilitlemez. Gelenler'deki her mal listeye girebilir (mal kabul, hızlı Alış girişi, ileride transfer). Raflama, başlık belgesi liste olan `MovementKind.Move`'dur; gerçekleşen defterden okunur, ayrı tablo yoktur. Sayımdaki rafa raflama ADR 0010 ayarından bağımsız reddedilir. Belge türü `DocumentKind.PutawayList = 7`, canlı konu `LiveTopic.Putaway = 8`; izinler `Inventory.Putaway.View/Perform/Export`.
- **Kapsam metninden farklar.** "Raflandı" saklanmaz ve listeye bakmaz: belgenin malı Gelenler'e girmiş ve orada kalmamışsa görünür (satışla ya da Raf Taşı ile çıkınca da). Bu, aşağıdaki "01'den devir" notundaki `ShelvedAt` alanının yerine geçer. Liste kendiliğinden açılmaz. "Raflanacak" liste kalanını değil, Gelenler'de malı olan (lokasyon, ürün) sayısını sayar.
- **Sapmalar.** 01'den devredilen parti kaynak belge indeksi (`IX_Batches_SourceDocument`) eklendi. `AddPutaway` göçündeki elle eklenen `ALTER SEQUENCE … NO CACHE` satırı göç yeniden üretilirse tekrar eklenmeli.
- **Bırakılanlar.**
  - "Raflandı" sorgusu ürünlerin bütün hareket geçmişini okur; yavaşlarsa `ToBinId` (Gelenler) ile daraltılır ya da `BatchId` indeksi eklenir (inceleme engine M4).
  - Kaynaksız liste FIFO ile kaynaklı bir listenin partisini alabilir; o liste "Gelenler'de mal kalmadı" ile kapanabilir. Toplamlar doğru kalır, kabul edildi (engine M5).
  - Aynı anahtarla farklı satır gönderilirse ilk liste döner (yalnız elle API çağrısında).
  - Gelenler'den listesiz çıkan mal, mal kabul **listesindeki** rozeti bir sonraki okumada değiştirir (belge sayfası canlı izler).
  - Canlı yenilemedeki sınırlar ADR 0014'te (her `Stock` sinyalinde Bekleyen İşler; `/raflama`'da 50'den sonra şerit).
