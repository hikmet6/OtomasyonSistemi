# Ayırma, defterin üstünde ince bir belgedir: satırlar hareketlerden türetilir, kalan miktar bakiyedir, belge kimliği işlem anahtarından türetilir

Issue 11 basit Ayırma'yı kurar: "Müşteri için ayır" malı Ayrılanlar'a taşır; mal oradan teslim edilir ya da iptal edilip rafa geri alınır. Plan Ayırma'yı `CustomerOrder (+Line, Allocation)` belgesinin bir türü olarak çiziyordu; Sipariş türü, tahsis ve toplama T2'de. 11 yalnız Ayırma'yı şöyle kurar:

- **Belge yalnız başlıktır** (`inventory.Reservations`): kod (`AYR-000001`, veritabanı dizisi `ReservationCodes`), lokasyon, müşteri, son gün, not, açık/kapalı. Ayrı bir satır tablosu yoktur.
- **Satırlar defterden okunur.** Bir ürünün Ayrılan, Teslim edilen ve Rafa dönen miktarı belgenin `Reserve`, `Deliver` ve `Unreserve` hareketlerinin toplamıdır. Ters hareket, asıl hareketin işaretli karşıtı olarak sayılır. **Kalan** miktar, belgenin Ayrılanlar'daki bakiyesidir. Belgenin bakiyeleri kendi süzgeçli indeksinden okunur (`IX_StockQuants_Document_Stocked`: `DocumentKind, DocumentId`, yalnız belgeli ve sıfırdan büyük satırlar).
- **Kapanış bakiyeden türetilir.** Belgenin bakiyesi kalmadığında belge kapanır, bakiye yeniden oluşursa (ileride bir ters hareketle) yeniden açılır. Ayrıntı ve her yazma kendi belgesini tam onarır (`RepairAsync`: kapatır ya da yeniden açar). Liste ise süzgecindeki bakiyesi bitmiş açık satırları kapatır ve yalnız gösterdiği sayfayı tam onarır; özet (`/summary`, 16'nın Bekleyen İşler'i) da saymadan önce bakiyesi bitmiş açık satırları kapatır; sayfa dışındaki kapalı bir belge, kendi sayfası ya da ayrıntısı okunduğunda yeniden açılır. Onarım bir kullanıcı adına yazılmaz (`UpdatedBy` boş kalır).
- **Belge kimliği işlem anahtarından türetilir**: SHA-256(`"reservation:" + firma + ":" + anahtar`) değerinin ilk 16 baytı. Aynı form iki kez gönderilirse aynı belgeye ve motorun aynı anahtarlı hareketine düşer, ikinci bir belge açılmaz.
- **Başlık, hareketle aynı transaction'da yazılır** (review 11 domain I1, platform M5). Motor, isteğin taşıdığı belge başlığını (`PostingDocumentHeader`) hareketten hemen önce, aynı transaction içinde ekler. Lokasyonda işlem yetkisi ve form denetimi başlıktan ve koddan önce yapılır. Motor reddederse, istek iptal edilirse ya da bağlantı koparsa başlık da geri alınır; hareketsiz başlık oluşmaz, telafi silmesi yoktur. Aynı anahtarla eşzamanlı iki gönderimden biri yazar, öbürü yazılanla yanıtlanır ya da 409 alır; başlık ile hareket hiçbir sırada ayrışmaz.
- **Aynı anahtarla yeniden gönderilen form, yazdığıyla yanıtlanır** (review 11 domain M1, M2). Tekrar, bugünün kurallarına (gerekçenin pasif olması, müşterinin pasif olması, belgenin kapanmış olması) yeniden takılmaz. Son gün de isteğin özetine (`RequestHash`) girer; aynı anahtar başka bir son günle 409'dur. "Kalan her şeyi teslim et / iptal et" tekrarında satırlar o anahtarın yazdığı hareketten yeniden kurulur. Gerekçeli bir işlemin tekrarı, anahtarın kaydettiği gerekçe metniyle kurulur; gerekçe özete kimliğiyle girer, bu yüzden adı değişen gerekçe tekrarı bozmaz, başka bir gerekçe ise 409 alır. Aynı anahtar başka bir belgeye, başka bir işleme ya da satırları adıyla sayan bir forma gönderilirse 409 döner.
- **Son gün sınırlıdır.** Açılışta son gün en çok varsayılan 7 gün sonrası olabilir. Daha ileri bir gün için Süre uzat yetkisi (`Inventory.Reservations.Extend`) gerekir. Hiçbir son gün bir yıldan ileri olamaz (açılışta da uzatmada da). Sınırlar sunucuda denetlenir, tarih seçicileri aynı sınırları gösterir. 7 gün bir varsayılandır; ileride ayarlardan değiştirilebilir (`ReservationLimits`).
- **Süre dolunca hiçbir şey kendiliğinden olmaz.** `ExpiresAt < bugün` (Europe/Istanbul) olan açık belge "süresi doldu" diye işaretlenir. Liste, ayrıntı ve özet uyarır; mal Ayrılanlar'da kalır. Son gün yalnız ileri alınabilir.
- **Son satış fiyatı ipucu lokasyonla sınırlıdır** (review 11 platform N1, domain M3). Kullanıcı yalnız görebildiği lokasyonlardaki satış ve teslimlerin fiyatını görür. Miktar, iki partiye bölünen bir kutu satırını tek satır sayar.

## Considered Options

- **Ayrı satır tablosu ve ayrı "kalan" sütunu.** Reddedildi. Bakiyeyle aynı bilgiyi ikinci kez tutar. Ters hareket ya da eşzamanlı teslim/iptal iki kaydı birbirinden ayırabilir ve onları uzlaştıran ek bir mekanizma gerekirdi.
- **Süresi dolan ayırmanın kendiliğinden iptal edilip rafa dönmesi.** Reddedildi. Plan ve issue 11 kabul ölçütü bunu yasaklıyor; mal, birisi karar verene kadar müşteriye ayrılı kalır.
- **Başlığı motor çağrısından önce ayrı yazıp ret olursa silmek.** İlk sürüm buydu; review 11 (domain I1, platform M5) değiştirdi. Silme, motorun hata vermesine bağlıydı: iptal edilen istek, kopan bağlantı ya da silmenin kendisinin hatası hareketsiz bir başlık bırakabiliyordu. Ayrıca yetkisiz bir kullanıcı da bir kod tüketiyordu.
- **Kod için `DocumentCounter` tablosu.** Brif bunu öneriyordu; yerine SQL Server dizisi kullanıldı. Dizi kilitsiz ve eşzamanlı 16 açılışta çakışmasız; boşluk bırakabilir, bu da bir ayırma kodu için kabul edilebilir.
- **Listenin her okumada tüm belgeleri onarması.** Reddedildi (review 11 domain M4, platform M4). Her okumada sayfasız iki UPDATE çalıştırıyordu.

## Consequences

- Teslim, iptal ve ters hareket yalnız defteri değiştirir; ayırma ekranı her zaman defterle tutarlıdır (`ReservationReadTests`, `ReservationConcurrencyTests` her turda defter = bakiye denetler).
- Liste okuması belge başına sabit sayıda sorgudur (5 ve 50 ayırmada aynı sorgu sayısı).
- 08'in dev tohumunun yazdığı belgesiz Ayrılanlar bakiyesi hiçbir ayırmaya bağlı olmadığından listede görünmez. Canlıda bu tür bakiye oluşmaz; 15 bunu bir rapor denetimi olarak ekleyebilir.
- **15'e devir:** Bir ayırma hareketini ters çeviren yol, ayırmasını kendisi onarmalıdır (`RepairAsync`). Liste kapalı bir belgeyi yalnız sayfasında gösterdiğinde yeniden açar.
- **T2:** Sipariş türü (`CustomerOrder`) ve tahsis bu belgenin yanına gelir. "Ayırma tek tıkla siparişe dönüşür" adımı bu belgeye başvurur ya da onu devralır. `DocumentKind` sayıları saklıdır, değiştirilmez.

## T2-03 ile değişenler (ADR 0016)

Yukarısı **Ayırma** türü için geçerlidir. Belge artık Müşteri Siparişi'dir ve ikinci bir türü (Sipariş) vardır:

- Satır tablosu vardır (`CustomerOrderLines`): Siparişin istediği miktar ve tahsisi ile iki türün fiyatı. Ayırmanın miktarları yine defterden okunur.
- Bakiyeden kapanış ve okurken onarım yalnız Ayırma'ya uygulanır. Sipariş, mal taşımadan tahsisli ya da bekleyen olabileceği için böyle kapatılmaz.
- Yeni belgeler `MS-` numarası ve `DocumentKind.CustomerOrder` alır (dizi `CustomerOrderCodes`); `AYR-` belgeleri olduğu gibi kalır. Kimlik öneki `reservation:` değişmedi.
- "Kalanı rafa geri al" artık "rafa geri al"dır (`/api/orders/{id}/return`); "iptal" Siparişin belge iptalidir.

## T2-04 ile değişen

- Numaralı belge (ayırma başlığı, teslim fişi) aynı transaction'da artık hareketten önce değil **en son**, reddedebilecek her denetimden sonra yazılır; numarası da o anda alınır (`PostingDocumentHeader.Adding`). Reddedilen bir işlem numara tüketmez. Sipariş (`MS-`) numarası da aynı biçimde son denetimden sonra alınır.
