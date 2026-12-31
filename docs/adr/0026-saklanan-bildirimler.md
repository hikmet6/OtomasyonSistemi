# Bildirim olayın işleminde saklanır; alıcı ve "tamamlandı" okurken belirlenir

Durum: kabul edildi (2026-12-31).

T2 issue 13; 0014'ün "saklanmayan bildirim" notunu değiştirir. Zil artık iki şey gösterir: **Bekleyen İşler** sayaçları ve saklanan **Bildirim**ler. Sahibin verdikleri: okundu bilgisi kişiye bağlıdır (S26), yalnız eylem isteyen olaylar bildirilir (S27, S8).

## Saklama

- Inventory modülünde iki tablo: `inventory.Notifications` (olay ve hedef lokasyon başına bir satır; metin ve alıcı yazılmaz) ve `inventory.NotificationReads` (bildirim + kişi). Okundu geri alınmaz. Göç `AddNotifications`; geriye dönük doldurma yoktur.
- `NotificationKind` numarayla saklanır ve gönderilir, **hiç yeniden numaralanmaz**: `UrgentOrder = 1`, `IncomingTransfer = 2`, `ReceiptDiscrepancy = 3`, `CountApproval = 4`, `ArrivedGoods = 5`.

| Tür | Ne zaman | Kim görür (izin, lokasyon) | Ne zaman bekler |
|---|---|---|---|
| 1, sipariş | **Sipariş** Acil açılır, Acil'e yükseltilir ya da Acil bir ayırma siparişe çevrilir | "Toplanacak" satırını gören, siparişin lokasyonu | sipariş açık ve Acil |
| 1, transfer | Acil sipariş depodan mal ister (Acil'e yükseltmede hazırlanan her bağlı transfer) | "Toplanacak transfer", gönderen | sipariş açık ve Acil, transferde toplanacak mal var |
| 2 | her araç çıkışı ("Sevke ekle" dahil) | "Gelecek transfer", alan | o araçtan henüz teslim alınmadı |
| 3 | kontrol farkla biter | "Açık uyuşmazlık" | karar ya da iade bekliyor |
| 4 | sayım farkla onaya gider | "Onay bekleyen sayım" | onay bekliyor |
| 5 | beklenen mal geldi | "Bekleyen ürünü gelen sipariş"; depodan gelen için "Teslim bekleyen" | mal hâlâ bekliyor |

- **Alıcı okurken belirlenir:** o anki izin (cihazın kanalında), lokasyon ve Bekleyen İşler satırının kendi kuralı (`PendingRows`). Alınan hak satırı hemen gizler (okundu istemek 404), verilen hak gösterir. Liste, sayı ve iki okundu ucu tek sorguyu kullanır (`NotificationScope.Visible`).
- **"Tamamlandı" okurken belirlenir**, sayaçların koşullarından. Biri işi yapınca herkeste biter; koşul yeniden doğarsa (uyuşmazlık kararı geri alınırsa) yeniden bekler. Biten satır okunmamış sayılmaz, listede sözcüğüyle durur: `Tamamlandı`, `İptal edildi`, `Acil değil`, `Yeniden sayılıyor`, `Artık beklemiyor`.
- **Yerine yenisi gelen satır** (aynı belge, tür ve lokasyonda daha yüksek sıra) listelenmez ve sayılmaz. Araç bildirimleri birbirinin yerine geçmez; 5'te serbest mal ile depodan gelen ayrı tutulur. Acil → Normal → Acil ikinci kez haber verir.
- Olayı yapan kişi 1-4'ü görmez; Bekleyen İşler onun için de sayar. **5'i yapan da görür:** malı giren kişi çoğu kez bir siparişin onu beklediğini bilmez.

## Yazma

- Satır olayın **kendi işleminde**, son yazım olarak eklenir; reddedilen ya da geri alınan işlem iz bırakmaz. Canlı sinyal commit'ten sonra gider.
- **Kilit yerine sıra numarası.** `Sequence` durum okunmadan **önce** okunur; araya giren yazar `IX_Notifications_DocumentId_Kind_BranchId_Sequence` benzersiz indeksini kırar ve **bütün deneme** baştan yapılır (sonraki deneme satırı görür). Bu denemeler deadlock denemelerinden ayrı sayılır (en çok 32). Yeni tahsis kilidi yoktur. Araç başına tek satırı ayrıca `IX_Notifications_Departure` tutar.
- Yinelenen istek yazıcıya ulaşmaz (işlem anahtarı ve durum denetimi); indeks arkadaki korumadır.

## Beklenen mal geldi

"Geldi" durumu saklanmaz ve tek bir harekete bakarak bilinmez (`OrderWaiting`: açık siparişin bekleyen satırı varken Raf + Gelenler − tahsis > 0). Bu yüzden işlem, etkileyebileceği siparişlerden hangilerinin "gelmiş" olduğunu yazmadan **önce** ve yazdıktan **sonra** okur; yeni olanlara bir satır yazar (`ArrivalNotifications`). Sipariş ürün başına değil bir kez gelir; işlemde açılan sipariş bildirilmez. Depodan istenen mal Gidecekler'e girince o sipariş için yalnız "Depodan istenen mal geldi" yazılır.

Bakılan işlemler:

- stoğa serbest mal ekleyen hareket;
- sipariş ya da bağlı transfer hareketi (ayrılan malı bırakabilir);
- gönderendeki kaybın (fire, sayım eksiği, hasar, geri alma, tahsisi aşan toplama) bir bağlı transferi kesmesi;
- hareketsiz işlemler: başka siparişin iptali ya da azaltılması, depodan istenenin geri çekilmesi, gönderenin bağlı transferi iptali.

Sıradan bir satış hiçbir ek sorgu yapmaz; kimsenin beklemediği bir giriş tek sorgu yapar.

## Canlı güncelleme (0014)

- Yeni konu `LiveTopic.Notifications = 11` (**numarası değişmez**). Belge adı taşımaz.
- Okundu yalnız o kişinin bağlantılarına gider: `LiveSignal.OnlyUserId` sunucuda kalır (`[JsonIgnore]`); birleştirme, hız sınırı ve kuyruk taşması kişiyi korur.
- "Mal geldi" ayrıca `Reservations` yollar: stok görmeyen sipariş kullanıcısı girişten başka türlü haberdar olmaz. Gelenler'i değiştiren hareket de aynı nedenle `Putaway` yollar (Raflanacak).
- İstemcide `Notifications` konusu yalnız bildirimleri okur, Bekleyen İşler'i değil; bildirimler ayrıca işi bitirebilen konularda (`Reservations`, `Transfers`, `Receiving`, `Counts`, `Stock`) okunur.

## Zil, rozet ve sayfa

- **Rozet Bekleyen İşler toplamıdır; her belge bir kez sayılır.** Sipariş ve transfer özetleri, kullanıcının gördüğü satırlar üzerinden tekrar sayısını verir (`Repeated`); istemci bunu düşer, sonuç en büyük satırdan küçük olmaz. Toplama, teslim ve gecikme tek iştir; gelen malı tahsis etmek ayrı iştir.
- Okunmamış bildirim rozete eklenmez, **yalnız bir noktadır** (sayısı panelde).
- Bildirime basmak okundu yapar; paneli açmak yapmaz. "Tümünü okundu say" görülen en yeniye kadardır.
- Pencere **30 gündür**. Hiçbir satır kendiliğinden silinmez. **Not (2026-12-31):** eski bildirimleri silen iş vardır, kapalı başlar (ADR 0027).

## Considered Options

- **Kişi başına satır yazmak.** Reddedildi. İzin ve lokasyon değişince eskir.
- **"Tamamlandı"yı ve metni saklamak.** Reddedildi. Her iş yolu eski satırları güncellemek zorunda kalırdı ve sayaçlardan ayrılabilirdi.
- **Commit sonrası işleyiciyle yazmak.** Reddedildi. Süreç ölürse bildirim kaybolur; ayrıca "geldi" hareketsiz de olur.
- **Girişlerin tahsis kilidi alması.** Reddedildi. Bugün kilit almayan yazmalar satışlarla kilitlenebilirdi; indeks ve yeniden deneme yeter.
- **Okunmamışı rozet sayısına eklemek.** Reddedildi. Aynı iş iki kez sayılırdı.
- **`Notifications` sinyalinde Bekleyen İşler'i de okumak.** Reddedildi. Bir bildirimi açmak her cihazda bütün kaynakları yeniden okuturdu.

## Consequences

- Tür numaraları ve konu numarası geri alınamaz.
- **`Down` bildirimleri ve okundu bilgisini kaybeder.** Belgeler etkilenmez.
- `MenuWalk` (zil panelinde ok tuşları) MudBlazor `MudMenu`'nün iki özel alanına (`_menuItems`, `_focusedIndex`) erişir. **Her MudBlazor yükseltmesinde bakılır**; alanlar değişirse zilin tuş testleri kırılır.

Kabul edilen sınırlar:

- Mal, başka bir açık işlem siparişi o mal için bekler hale getirirken girerse ikisi de ötekini görmez ve "mal geldi" yazılmaz; Bekleyen İşler sayacı siparişi yine gösterir.
- Depodan istenen mal teslim edildikten sonra siparişin kendi rafından mal toplanırsa, o bildirimi hiç okumamış kişide yeniden bekler ve okunmamış görünür. Kesin ayrım malın hareket başına izlenmesini isterdi.
- `/bildirimler`'de 50. satırın altındaki bir değişiklik "Liste değişti" şeridini çıkarmaz.
- Yalnız zamanla olan değişiklik (30 günü doldurma) sinyal yollamaz; sonraki okumada görünür.
- Sipariş, sayım, mal kabul ve raflama satırları yalnız görüntülenen lokasyonları da sayar (bugünkü gibi); transfer satırları saymaz. Bildirimler aynı kurala uyar.
- Canlı sinyal hakkı olmayan bazı kullanıcılara da ulaşır (veri taşımaz; uçlar kesin süzer).
- Numarası daha küçük olup geç commit edilen bir satır "Tümünü okundu say" ile okunmuş olabilir (milisaniyelik pencere).
