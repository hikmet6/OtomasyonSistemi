# Transfer: yalnız varışta hareketin iki lokasyonu olur; yoldaki mal gönderenin Yoldaki alanındadır

Durum: kabul edildi (2026-12-28).

T2 issue 06: mal bir lokasyondan diğerine toplanarak, araçla ve teslim alınarak gider. Sahip kararları: yoldaki mal teslim alınana kadar gönderenindir, belgeyi iki taraf görür (S15); eksik mal yolda görünür kalır, sorumlu "bulundu / gönderende kalmış / kayıp" der (S16). Çelişki 8: defterde "bir hareket tek lokasyondadır" (ADR 0013) kuralının transferdeki hali bu ADR'dedir.

## Yoldaki

- **Yoldaki, gönderen lokasyonun `InTransit` alanıdır; bakiye transfer belgesini (`DocumentKind.Transfer`) taşır.** Stok Durumu, arama, Satılabilir ve maliyet sorguları değişmeden "yoldaki mal gönderenin" der.

## Hareketler

| No | Tür | Kaynak → hedef | Lokasyon |
|---|---|---|---|
| 20 | `TransferDispatch` "Araç çıktı" | Gidecekler → Yoldaki (fazla malda raf ya da Gelenler → Yoldaki) | gönderen |
| 21 | `TransferReceipt` "Transfer teslim alma" | gönderenin Yoldaki → hedefin Gelenler | ikisi |
| 22 | `TransferReturn` "Transfer: gönderende kalan" | Yoldaki → raf ya da Gelenler | gönderen |
| 23 | `TransferLoss` "Transfer kaybı" | Yoldaki → yok | gönderen |

- Toplama yine `Pick`, Gidecekler'den rafa dönüş yine `Unreserve`'dür; belgeleri transferdir. `Transfer` belgesi başka hiçbir türde kabul edilmez (ters hareket dışında). 22 ve 23 gerekçe ister.
- **İki lokasyona dokunan tek tür 21'dir.** `StockMovements.ToBranchId` yalnız onda doludur, `BranchId` gönderendir. Bütün kaynaklar bir lokasyonda, bütün hedefler bir başka lokasyondadır. İşlem erişimi 21'de hedefte, öbür her türde `BranchId`'de aranır. Canlı sinyal iki lokasyonu taşır.
- Raporlar 21'i iki taraftan birini görene verir; öbür transfer hareketlerini yalnız göndereni görene. Yalnız bir tarafı gören, öteki tarafın raf kimliğini almaz.
- **20-23 ve transfer belgeli `Unreserve` genel "Geri al"da reddedilir** ("Transfer hareketi transfer ekranından düzeltilir."). Transferin `Pick`'i geri alınabilir.

## Belge

- **Durum** (`TransferStatus`): Hazırlanıyor → Yolda → Teslim alındı; İptal yalnız Hazırlanıyor'da ve Gidecekler'de transferin malı yokken. Yoldaki'de mal kalmayınca Teslim alındı olur; teslim alınmadan tümü "gönderende kalmış" ya da "kayıp" olsa da. Teslim alındı'ya fazla mal eklenince yine Yolda olur.
- **"Eksik var"** saklanmaz; sunucuda tek kuraldır (`TransferItem.HasMissing`, sayfa ve liste gösterir): son teslim almadan önce gönderilmiş mal hâlâ yoldadır. Brief'teki K6'nın "en az bir teslim alma var ve Yoldaki > 0" sözünden ayrılır: yola yeni çıkan eklenmiş fazla mal eksik sayılmaz.
- **Açmak tahsis etmez, mal tutmaz.** Toplama kaynakta toplama listesiyle yapılır (ADR 0017).
- **Her "Araç çıktı" ve her "Sevke ekle" bir sevk fişi alır** (`SF-000001`); fiş yalnız eklenir, fiyat ve raf taşımaz. Transfer `TR-000001` numarasıyla kalır.
- Gönderilen, teslim alınan, dönen ve kaybolan miktarlar saklanmaz; defterden türe göre okunur. Yoldaki kalan bakiyedir.
- **Fazla mal** (`TransferSurplusState`): alıcı bildirir, gönderen "Sevke ekle" (tür 20) ya da gerekçeyle "Reddet" der. Eklenene kadar alıcının stoğunda görünmez.
- Kilit sırası: tahsis satırları → raflar → partiler → bakiyeler → transfer başlığı → toplama listesi. Belge adımı başlığı beklenen durum koşuluyla günceller.

## Considered Options

- **İki bağlı tek lokasyonlu hareket** (gönderende çıkış, hedefte giriş). Reddedildi. Motorun aynı transaction'da iki hareket, tek anahtarla iki sonuç ve var olan partiyle giriş satırı öğrenmesini isterdi.
- **Yoldaki malı hedefin alanında tutmak.** Reddedildi (S15).
- **Yoldaki'yi bakiyesiz, yalnız belgede tutmak.** Reddedildi. Mal stoktan kaybolurdu.

## Consequences

- **Kalıcı biçimler:** hareket türleri 20-23, `StockMovements.ToBranchId`, `TransferStatus` 1/2/3/4, `TransferSurplusState` 1/2/3, seriler `TR-` ve `SF-`, `LiveTopic.Transfers = 10`.
- **İzinler:** `Inventory.Transfers.View / Create / Receive / Resolve / Export`; Resolve ve Export başlangıçta Şube Sorumlusu'ndadır.
- **Maliyet erişimi** partiyi transferle teslim alan lokasyonları da sayar (ADR 0015). Bir mal kabulün maliyeti, partisini transferle alan her lokasyonda okunur.
- Ters transferle geri gelen mal Gelenler'e belgesiz iner; eski mal kabulü, mal raflanana kadar yeniden raflama bekler görünür.
- "Rafa geri al" transferin açık toplama listesini kapatır (siparişte kapatmaz).
- Aynı ürünü ikinci bir liste topladıktan sonra eski listenin toplaması geri alınırsa, ikinci liste "toplandı" demeye devam eder. Stok doğrudur; liste kapatılıp yenisi açılır.
- **Göçler ve geri dönüş:** `AddTransfers`, `AddTransferViews` (Reporting), `AddDispatchSlips`, `AddTransferSurpluses`. Reporting göçü Inventory'ninkilerden **önce** geri alınır (ADR 0013). Inventory geri dönüşü transfer ya da transfer hareketi (50004), sevk fişi (50005), fazla mal bildirimi ya da tür 22-23 hareketi (50006) varsa reddedilir; yedekten dönülür. Sıradaki boş hata numarası 50007'dir. `AddDispatchSlips`'ten önce gönderilmiş transferlerin fişi yoktur (yalnız geliştirme verisi).

## T2-08 ile değişenler (ADR 0021)

- **21 "Transfer teslim alma":** siparişe bağlı transferde hedef, Gelenler'in yanında siparişin Gidecekler'i de olabilir.
- **"Açmak tahsis etmez, mal tutmaz"** yalnız bağsız transfer için doğrudur; bağlı transfer açılırken kaynakta tahsis eder.
- **Kilit sırası:** transfer başlığı ile toplama listesi arasında sipariş başlıkları vardır; tahsis satırları birden çok lokasyonun olabilir.
- **İptal** bağlı transferde sistemce de yapılır: sipariş iptal edilir ya da azaltılır, ya da son toplanan mal rafa döner.
- 50007 `AddOrderTransfers`'e verildi; sıradaki boş hata numarası 50008'dir.
