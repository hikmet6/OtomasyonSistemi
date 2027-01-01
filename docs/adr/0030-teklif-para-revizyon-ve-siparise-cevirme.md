# Teklifte para birimi satır başınadır, gönderilen revizyon kilitlenir, siparişe çevirme saklanan bir kayıtla yinelenebilir

Durum: kabul edildi (2027-01-01).

Dövizli, revizyonlu, alternatif kalemli ve tek tıkla siparişe dönen teklif (issue 03–07; sahip kararları S39–S47).

## Para

- Her satır TRY, USD ya da EUR taşır. Toplamlar para birimi başınadır; para birimleri eklenmez.
- Fiyatlar KDV hariçtir. Satırda liste fiyatı, iskonto yüzdesi ve net fiyat ayrı saklanır. KDV oranı satırdadır; varsayılanı Teklif Ayarları'ndadır (20), stok kartında KDV alanı yoktur.
- Hesabın tek yeri `QuoteMath`'tir (`Crm.Contracts`); sunucu, ekran ve PDF onu kullanır.
- Yuvarlama yarımdan yukarıdır (`AwayFromZero`): net 4 hane, iskonto 2 hane, satır tutarı 2 hane, KDV oranın matrah toplamından 2 hane.
- Liste fiyatı varken boş bırakılan yüzde, liste ve net fiyattan hesaplanıp saklanır.
- Kartlı satırın miktarı siparişteki kurala uyar (`StockQuantityRules`, `Catalog.Contracts`): kartın temel birimine çevrilince o birime uymalıdır; alternatif kartlar da.
- Teklifte bağlayıcı kur yoktur. İsteğe bağlı bilgi kurları yalnız TL karşılığını gösterir; PDF'e ve siparişe geçmez.

## Revizyon ve kilit

- Gönderilen revizyon bir daha değişmez (serbest satırı karta bağlamak dışında). Değişiklik yeni revizyondur; eskiler okunur.
- Kilidi veritabanı da tutar: gönderilmiş revizyonu ve satırlarını değiştiren her yazma tetikleyicide durur, yalnız `OrderProductId` yazılabilir. `QuoteLines`'a eklenen her sütun tetikleyiciye de eklenir; metinler baytlarıyla karşılaştırılır. Teklifin geçmişi de yalnız eklenir (tetikleyici).
- Tetikleyiciler revizyonu, satırlarını ve geçmişi tutar. Gönderilmiş teklifin müşterisini (`Quotes`) yalnız sunucu korur.
- Her işlem önce teklif satırını kilitler ve teklifin sürümünü ilerletir. Gönderme ve taslak silme revizyonun, öbür işlemler teklifin sürümünü ister; sürümsüz işlem 400 alır (ADR 0028'den ayrılır: bu uçların eski sekmesi yoktur).
- Cevabı kaybolan işlem yinelenebilir: istek özeti (kullanıcı, işlem, sürüm, içerik) geçmişte saklanır; aynı istek ikinci kez iş yapmaz ve teklifin son halini döner.
- Bir teklifte en çok bir gönderilmemiş revizyon vardır. Silinen taslağın numarası yeniden verilir.
- Durum saklanmaz, hesaplanır. Teklif silinmez.

## Alternatif ve açık miktar

- Alternatif, bir ana satırın altındadır; miktarı ve birimi onunkidir, kartı, metni, fiyatı, dövizi ve KDV'si kendinindir. Toplama girmez.
- Açık miktar = ana satır miktarı − o kalemden (ana ya da alternatif) sipariş olan. Yeni revizyon yalnız açık miktarı kopyalar.
- Teklif stok ayırmaz.

## Siparişe çevirme

- Crm, Inventory'nin `ICustomerOrders` sözleşmesini çağırır.
- Önce teklif kilitliyken "bekliyor" kaydı yazılır ve miktarı alınmış sayılır. Sonra o kaydın kimliğinden türeyen anahtarla, yalnız saklanan satırlardan kurulan istek gönderilir. Ret kaydı siler; başarı adayı müşteri yapar ve kaydı tamamlar.
- Arada kesilirse kayıt bekler ve "Tamamla" ile bitirilir; her adım yinelenebilir. Bir teklifte en çok bir bekleyen kayıt vardır; o bitmeden teklif revize edilmez, kapatılmaz. Yeni bir çevirme önce onu bitirir.
- Tamamlarken gelen ret, kaydı yalnız sipariş yoksa ve ret isteğin kendisindeyse (400) siler; yetkisi olmayan biri başkasının kaydını silemez.
- İkinci adım teklif satırını sipariş yazılırken de kilitli tutar: bir teklifte aynı anda tek çevirme yürür. Inventory teklife hiç dokunmadığı için iki modül birbirini bekletmez.
- Siparişin anahtarı `quote-order:` + kaydın kimliğidir; bu biçim ve istek özeti değişmez.
- `Crm.Quotes.Manage`, `Reservations.Create` ve `Price.View` birlikte gerekir. Fiyat görme izni yoksa fiyatlar sessizce düşmez, istek reddedilir.
- Siparişe net fiyat gider, kur boştur.

## Considered Options

- **Teklif başına tek para birimi.** Reddedildi (sahip, S40).
- **Teklifte ya da siparişte kuru sabitlemek.** Reddedildi (S41). Kur fatura gününün kurudur.
- **Gönderilmiş teklifi yerinde düzeltmek.** Reddedildi (S44). Müşteriye ne verildiği kaybolurdu.
- **İki modüle tek transaction'da yazmak.** Reddedildi. Modüllerin DbContext'leri ayrıdır ve yalnız sözleşmeyle konuşurlar (ADR 0001).

## Consequences

- **Kalıcı biçimler:** `TK-000001` (`crm.QuoteCodes`), `LiveTopic.Quotes = 13`; kapanış Kaybedildi=1, Kapatıldı=2; kayıp nedeni Fiyat=1, Teslim süresi=2, Stok yok=3, Diğer=4.
- Siparişte satır ürün başınadır (ADR 0016): aynı kart farklı fiyatla iki kez seçilirse ayrı siparişler gerekir.
- İptal edilen sipariş teklifteki miktarı yeniden açmaz.
- Siparişin fiyatı sonradan değişebilir (ADR 0018); teklif verildiği gibi kalır.
