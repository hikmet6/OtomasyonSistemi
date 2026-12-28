# 07 – İkmal önerisi ve min/maks raporu

Status: ready-for-human
Blocked by: 06, T1-13

## Kapsam

- Mağazada min altında olup depoda bulunan ürünler; seçilenlerden transfer açılır. Öneri miktarı maks seviyesine tamamlar (maks yoksa min). Min/maks yoksa liste elle yapılır.
- Min Altı / Maks Üstü raporu.

## Kabul ölçütleri

- [x] Yoldaki ve açık transferdeki miktar ikinci kez önerilmez.
- [x] Öneri deponun satılabilir stoğunu (tahsis düşülmüş) aşmaz.
- [x] Miktar değiştirilebilir; öneri kendisi stok yazmaz.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S18: maks seviyesine tamamlanır (maks yoksa min).
- Çelişki 9: Min Altı / Maks Üstü raporu bu iştedir.

## Comments

**2026-12-28 — yapılan (commit 7f9e86c..5458016).** Göç, yeni yazma yolu, yeni izin ve ADR yok.

- **İkmal Önerisi** (`/ikmal`, `GET /api/replenishment`; `Transfers.Create` + `Inventory.Stock.View`, gönderende İşlem, teslim alanda Görüntüle): seçilen satırlar var olan transfer açışıyla tek `TR-` olur. En çok 500 satır döner (`TransferLimits.MaxLines`); `Total` hepsini, `WithoutStock` min altında olup gönderende boşta malı olmayanları sayar.
- **Min Altı / Maks Üstü** (`/min-maks-raporu`, `GET /api/replenishment/levels`; `Inventory.Stock.View`, yalnız görülen lokasyonlar) ve Excel'i (`MinMaxExportSource`, `Inventory.Stock.Export`).
- Katalogdan yeni okuma: `IProductCatalog.ListLocationLevelsAsync`. Hesap `Inventory/Replenishment/` içinde; her okumada yapılır, hiçbir şey saklamaz. Stok ve açık transferler tek SNAPSHOT'ta okunur (`InventoryExportSnapshot.ReadAsync`).
- İki sayfa canlı yenilenir; elle yazılan miktar korunur. Cevabı kaybolan istek aynı anahtarla yeniden gönderilir.
- `/ikmal`, `/min-maks-raporu` ve Stok Durumu'nun arama kutusu yazarken arar (`ListSearch`); tek karakter arama yapmaz, listeyi olduğu gibi bırakır. İstek yoldayken (ya da cevabı kayıpken) arama bekler.
- SNAPSHOT okumaları bağlantıyı havuza dönmeden READ COMMITTED'a geri alır (`SnapshotReads<TContext>`, ADR 0013).

**Formüller.**
- Eldeki = Satılabilir + Yolda + İstenen (`LocationHolding.OnHand`). Satılabilir = Raf + Gelenler − tahsis. Yolda = teslim alan lokasyona gelen Yolda transferlerin Yoldaki bakiyesi; İstenen = Hazırlanıyor transferlerin satır miktarı (toplanmış kısmı ayrıca eklenmez).
- Gönderende boşta = max(0, gönderenin Satılabilir'i − oradan çıkan Hazırlanıyor transferlerin toplanmamış miktarı).
- Öneri: Eldeki < min ise (maks, yoksa min) − Eldeki; kesirli olmayan birimde tama, kesirli birimde 0,001'e yukarı yuvarlanır; boşta miktarı aşmaz (o aşağı yuvarlanır). Sıfır kalan satır listeye girmez.
- Rapor: Min altı farkı = min − Eldeki (Eldeki < min); Maks üstü farkı = Eldeki − maks (Eldeki > maks).

**Sahibine sorulmadan verilen kararlar (hepsi sonradan değiştirilebilir).**
1. Yoldaki eksik mal, gönderen karar verene kadar gelecek sayılır.
2. Kontrolde ve Bekleyen talep sayılmaz; teslim alan lokasyondan çıkacak açık transfer düşülmez.
3. Yalnız min'in altında öneri (eşitse yok); yalnız maks'ı olan ürün önerilmez.
4. Gönderenin min'i korunmaz.
5. Kesirler yukarı yuvarlanır.
6. Gönderende boşta malı olmayan ürün öneride görünmez, yalnız sayılır ve rapora bağlantı verilir.
7. Pasif ve seri takipli kart önerilmez; pasif kart Maks Üstü'nde görünür.
8. Teslim alan lokasyonda en az Görüntüle erişimi istenir; erişimi olmayan elle transfer açar.
9. Rapor raftakine değil Eldeki'ye bakar.
10. Yeni izin, Bekleyen İşler satırı ve ADR yok; transfer "öneriden açıldı" diye işaretlenmez.
11. Gönderen varsayılanı kullanıcının İşlem yaptığı ilk depo, teslim alan varsayılanı mağazadır; depo→depo ve mağaza→depo serbesttir.
12. Açmadan önce liste yeniden okunur: seçili satır düşmüş ya da önerisi küçülmüşse gönderilmez. Bu denetim yalnız istemcidedir; sunucu kilidi yoktur.

**Kabul edilenler.**
- Tek lokasyonda min altında 50.000 ürünle 3,5 sn, 2.000 ürünle 1,7 sn.
- Kart adları ve min/maks seviyeleri dosyanın stok anlık görüntüsü (snapshot) dışında okunur.
- İki cihaz aynı anda basarsa iki transfer açılabilir (fazlası iptal edilir).
- Aramaya yazıp kutudan çıkmadan 0,3 saniye içinde "Transfer aç"a basılır ve cevap o arada gelirse, ret ya da "Öneri değişti" yazısı arama başlayınca silinebilir. Yanlış bir şey gönderilmez.

**Sahipte kalan kontroller:** 06'da yazılanlara ek olarak yalnız Excel dosyasının gerçek Excel'de açılması.
