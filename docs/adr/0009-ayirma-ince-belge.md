# Ayırma, defterin üstünde ince bir belgedir: satırlar hareketlerden türetilir, kalan miktar bakiyedir, belge kimliği işlem anahtarından türetilir

Issue 11 basit Ayırma'yı kurar: "Müşteri için ayır" malı Ayrılanlar'a taşır; mal oradan teslim edilir ya da iptal edilip rafa geri alınır. Plan Ayırma'yı `CustomerOrder (+Line, Allocation)` belgesinin bir türü olarak çiziyordu; Sipariş türü, tahsis ve toplama T2'de. 11 yalnız Ayırma'yı şöyle kurar:

- **Belge yalnız başlıktır** (`inventory.Reservations`): kod (`AYR-000001`, veritabanı dizisi `ReservationCodes`), lokasyon, müşteri, son gün, not, açık/kapalı. Ayrı bir satır tablosu yoktur.
- **Satırlar defterden okunur.** Bir ürünün Ayrılan, Teslim edilen ve Rafa dönen miktarı belgenin `Reserve`, `Deliver` ve `Unreserve` hareketlerinin toplamıdır. Ters hareket, asıl hareketin işaretli karşıtı olarak sayılır. **Kalan** miktar, belgenin Ayrılanlar'daki bakiyesidir.
- **Kapanış bakiyeden türetilir.** Belgenin bakiyesi kalmadığında belge kapanır, bakiye yeniden oluşursa (ileride bir ters hareketle) yeniden açılır. Her okuma ve yazma bunu önce küme olarak onarır (`RepairAsync`), bu yüzden durum sütunu bakiyeden geri kalamaz.
- **Belge kimliği işlem anahtarından türetilir**: SHA-256(`"reservation:" + firma + ":" + anahtar`) değerinin ilk 16 baytı. Aynı form iki kez gönderilirse aynı belgeye ve motorun aynı anahtarlı hareketine düşer, ikinci bir belge açılmaz. Başlık satırı motor çağrısından önce yazılır. Motor reddederse ve belgeye bağlı bir hareket yoksa satır geri silinir.
- **Süre dolunca hiçbir şey kendiliğinden olmaz.** `ExpiresAt < bugün` (Europe/Istanbul) olan açık belge "süresi doldu" diye işaretlenir. Liste, ayrıntı ve özet uyarır; mal Ayrılanlar'da kalır. Son gün yalnız ileri alınabilir.

## Considered Options

- **Ayrı satır tablosu ve ayrı "kalan" sütunu.** Reddedildi. Bakiyeyle aynı bilgiyi ikinci kez tutar. Ters hareket ya da eşzamanlı teslim/iptal iki kaydı birbirinden ayırabilir ve onları uzlaştıran ek bir mekanizma gerekirdi.
- **Süresi dolan ayırmanın kendiliğinden iptal edilip rafa dönmesi.** Reddedildi. Plan ve issue 11 kabul ölçütü bunu yasaklıyor; mal, birisi karar verene kadar müşteriye ayrılı kalır.
- **Belgeyi motorun transaction'ına gömmek** (başlık ve hareket tek transaction'da). Şimdilik gerekmedi. Deterministik kimlik ve "hareketsiz başlığı sil" telafisi yarım kalan bir belgeyi ya temizler ya da bir sonraki aynı anahtarlı gönderimde tamamlar. Belgeye yazılan ilk ters hareket 15'te gelir; o zaman yeniden bakılır.
- **Kod için `DocumentCounter` tablosu.** Brif bunu öneriyordu; yerine SQL Server dizisi kullanıldı. Dizi kilitsiz ve eşzamanlı 16 açılışta çakışmasız; boşluk bırakabilir, bu da bir ayırma kodu için kabul edilebilir.

## Consequences

- Teslim, iptal ve ters hareket yalnız defteri değiştirir; ayırma ekranı her zaman defterle tutarlıdır (`ReservationReadTests`, `ReservationConcurrencyTests` her turda defter = bakiye denetler).
- Liste okuması belge başına sabit sayıda sorgudur (5 ve 50 ayırmada aynı sorgu sayısı).
- 08'in dev tohumunun yazdığı belgesiz Ayrılanlar bakiyesi hiçbir ayırmaya bağlı olmadığından listede görünmez. Canlıda bu tür bakiye oluşmaz; 15 bunu bir rapor denetimi olarak ekleyebilir.
- **T2:** Sipariş türü (`CustomerOrder`) ve tahsis bu belgenin yanına gelir. "Ayırma tek tıkla siparişe dönüşür" adımı bu belgeye başvurur ya da onu devralır. `DocumentKind` sayıları saklıdır, değiştirilmez.
