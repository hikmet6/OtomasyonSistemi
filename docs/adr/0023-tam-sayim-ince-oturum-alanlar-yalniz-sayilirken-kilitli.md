# Tam sayım sayımların üstünde ince bir oturumdur; alanlar yalnız sayılırken kilitlenir

Durum: kabul edildi (2026-12-29).

T2 issue 10: bir lokasyonun bütün rafları, Gelenler'i ve Hasarlı'sı satış sürerken sayılır ve hangi yerin sayıldığı görülür. Sahip kararları: yalnız o an sayılan raf kilitlenir (S22); tam sayım numara alır (S35: b); Ayrılanlar ve Gidecekler'i program listeler, çalışan gözle bakar, kontrol kaydedilmez (S36: a). Bu ADR ADR 0010'un ve 0019'un bazı cümlelerini değiştirir; oralarda ek not vardır.

## Tam sayım ince bir kayıttır

- **`CountRounds`** (`TS-000001`, dizi `CountRoundCodes`, önbelleksiz; numara her denetimden sonra çekilir). Lokasyon başına tek açık tam sayım (süzgeçli benzersiz indeks). Kimlik işlem anahtarındandır (ön ek `count-round:`). `CountSessions` değişmez ve oturuma bağlanmaz: bir yerin sayılıp sayılmadığı, sayımın bitiş anının tam sayımın başlangıcından sonra olmasından türetilir.
- **Kapsam bütün lokasyondur:** aktif raflar (boşlar dahil), Gelenler, Hasarlı. Açıkken liste her okumada türetilir. Kimse rafa atanmaz; ilk başlatan alır.
- **Başlatmak ve bitirmek** `Inventory.Counts.Approve` ve lokasyonda İşlem ister; görmek `Counts.View`. Yeni izin yoktur. Oturum yanıtları miktar ya da "fark var" bilgisi taşımaz.
- **Bitirme elledir.** Lokasyonda açık ya da onay bekleyen sayım varken reddedilir. **Sayılmayan yer kaydedilir, hiçbir zaman sıfırlanmaz.** Bitirme, kullanıcıya gösterilen sayılmayan yer sayısını onaylatır (`ConfirmUncounted`); gerçek sayı daha büyükse yeniden sorulur. Her yerin o anki kodu ve sayımı `CountRoundShelves`'e yazılır; bitmiş tam sayım oradan okunur ve yeniden açılmaz.
- **Onay raf raf** var olan sayım ekranındandır; toplu onay yoktur.

## Alan yalnız sayılırken kilitlidir

Raf sayımı ADR 0010'daki gibidir: onaya kadar kilitli kalır. Gelenler ve Hasarlı ise onay saatlerce sürebildiği için bitirildiği anda açılır.

- **Sonuç bitirmede saklanır** (`CountResults`, o anın sistem ve sayılan miktarı) ve onay bu farkı **bugünkü stoğa** yazar. "Yeniden say" alanı yeniden kilitler, satırları ve sonucu siler; alan baştan sayılır. Geri gönderme anı `CountSessions.ReviewedAt`'e yazılır: "sayım sırasında giren mal" listesi alanda o andan başlar. İptal sonucu siler. Onay bekleyen sayım varken aynı alanda ikinci sayım açılmaz.
- **Sayılırken alandan mal çıkamaz, (ayar açıkken) giremez.** Sayan yeni geleni eskisinden ayıramazdı.
- **Sayım hareketi alanlara yalnız sayım belgesiyle yazar** (`CountAdjustment` + `CountSession`); Düzeltme girişi yazamaz.
- **Hasarlı'da karar bekleyen mal sayıma girer**, çünkü kör sayan onu ayıramaz. Fark yalnız belgesiz mala yazılır. Onaylayan karar bekleyen malı görür.
- **Gelenler'de "Bulunamadı"** işaretlenebilir (ADR 0019 ek notu).

## Onaylayana söylenen ve onayı durduran

Sayanın Gelenler'de neyle karşılaştığını hiçbir kural bilemez: orada duran mal defterde henüz bir belgede olabilir ya da defterden önce yerinden alınmış olabilir. Bu yüzden alan onaylayanı, **farkı olan her ürün için** şunları görür:

- **Belgede ya da yolda olan mal** (`CountReview.InDocuments`): kontrolü bitmemiş mal kabuller; Gelenler sayımında ayrıca Hasarlı'da mal kabule bağlı mal, Gidecekler, Ayrılanlar, buraya gelen ve buradan gönderilip teslim alınmamış transferler, karara bağlanmamış transfer fazlaları; eksikte raflanacak ve toplanacak (işaretlenmemiş) miktarlar.
- **Bitirmeden sonraki hareketler** (`MovedSinceFinish`), farkın yönünde.

Alan incelemesinin damgası ikisini de kapsar. Onay işlemi içinde şu retler vardır; reddedilen onay hiçbir şey yazmaz, sayım Onay bekliyor kalır:

| Ne olmuş | İleti |
|---|---|
| Sayım bu arada geri gönderilip yeniden bitirilmiş (ya da gösterilen resim eskimiş) | "Sayım siz bakarken değişti; ekranı yenileyin." |
| Farklı üründe bitirmeden sonra düzeltme ya da muhafaza değişikliği yazılmış, ya da bitirmeden önceki bir hareket geri alınmış | "Sayımdan sonra bu maldan bir kayıt düzeltilmiş; fark iki kez yazılmasın diye 'Yeniden say' ile geri gönderin." |
| Fazla sayılan ürün, bitirmede açık ya da yolda olan belgeyle sonradan girmiş | "Bu maldan sayımdan sonra {belge kodu} ile giriş yapılmış; sayılan mal o olabilir. 'Yeniden say' ile geri gönderin." |
| Eksik sayılan mal sonradan çıkmış | "Sayımdan sonra buradan mal çıkmış; 'Yeniden say' ile geri gönderin." |
| Hasarlı'da eksik yalnız karar bekleyen maldan karşılanabiliyor | "Eksik, karar bekleyen maldan; önce uyuşmazlığı sonuçlandırın." |

"Sonradan giriş" reddi mal kabul ve transfer teslim alma hareketlerine bakar. **Yeniden girilen belge de sayılır:** bitirmede açık olan bir mal kabul sonra iptal edilip aynı ürün yeni mal kabulle girilmişse, ya da yoldaki transfer "Gönderende kalmış" denip yeniden gönderilmişse, yeni belgenin girişi de onayı durdurur. Sonradan geri alınmış giriş durdurmaz.

## Belge alanları sayılmaz

Ayrılanlar ve Gidecekler'deki her bakiye bir siparişe ya da transfere bağlıdır. Tam sayım sayfası Raf İçeriği'ne bağlantı verir; eksik mal belgeden "Rafa geri al" ile bir rafa yazılıp o raf sayılır. Kontrol kaydedilmez (S36).

## Considered Options

- **Alanı onaya kadar kilitlemek.** Reddedildi. Mal kabul, teslim alma ve raflama onay boyunca dururdu.
- **Alan sayılırken girişi serbest bırakmak.** Varsayılan olarak reddedildi; `BlocksEntry` ayarı raflardaki gibi geçerlidir.
- **Belge alanını kör sayıp farkı yazmak.** Reddedildi. Eksiğin hangi siparişten düşeceği belli değildir; belge durumu bakiyeden okunur.
- **Belge belge "var/eksik" işaretlemek** (S36 b). Sahip reddetti.
- **Numarasız tam sayım** (S35 a). Sahip reddetti.
- **`CountSessions`'a oturum bağı ya da başlığı genişletmek** (ADR 0010'un öngördüğü). Reddedildi. Üyelik zamandan bulunur; sayım adımları değişmez.

## Consequences

- **Kalıcı biçimler:** `TS-` serisi; `CountRounds`, `CountRoundShelves`; onay bekleyen alan sayımında `CountResults`. Yeni `MovementKind`, `DocumentKind`, `LiveTopic` (başlatma ve bitirme `Counts` yayar) ve izin yoktur. Excel anahtarı `tam-sayim`.
- **`CountRoundShelves.CountId`, `CountSessions`'a `Restrict` ile bağlıdır:** bir tam sayımın gösterdiği sayım, tam sayım silinmeden silinemez. `BinId`'de yabancı anahtar yoktur.
- **Göç ve geri dönüş.** Tek Inventory göçü `AddCountRounds`. Tam sayım varsa `Down` THROW 50009 ile reddeder; yedekten dönülür. Sıradaki boş hata numarası 50010'dur. **Ek not (2026-12-30):** 50010'u `WidenDerivedPrices` aldı (ADR 0013); sıradaki boş numara 50011'dir. Alan sayımlarında göç yoktur; eski sürüme dönülecekse önce onay bekleyen alan sayımları onaylanır ya da iptal edilir.
- Onay bekleyen raflar kilitli kalır; onay gecikirse o raflardan satış yapılamaz.

Kabul edilen sınırlar:

- Onaydan sonra eski bir hata geri alınırsa aynı fark ikinci kez yazılmış olur.
- Listesiz raflanmış ve henüz kimsenin açmadığı mal kabulün malı listelenemez: kaydı yoktur.
- Mal eksikken, sayılmaması gereken başka mal (ör. kontrolü bitmemiş) sayılıp yerini doldurursa sayım tutar; hiçbir kural bunu göremez.
- Sayım sırasında yolda olan transfer, sayılanla ilgisi olmasa da onayı durdurur; yeniden sayım gerekir.
- Hasarlı'daki eksik yalnız serbest maldan düşer.
- Açık bir mal kabulden bitirmeden sonra silinip yeni bir kabulle girilen satır, ya da iptal edilen kabulün düz stok girişiyle yazılan malı onayı durdurmaz; onaylayan bunları yalnız hareketler arasında görür. İkisi de koddan okundu, test edilmedi. Sayımdan sonra onaylanan mal kabul fazlasının (`ReceiptRelease`) Gelenler'e geçişi de koddan okunduğuna göre yalnız hareketlerde görünür.
