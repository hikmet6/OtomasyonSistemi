# Otomasyon – Envanter

Rulman, kayış, zincir, gres, kaplin ve keçe tedarik edip satan bir işletmenin mağaza ve depolarındaki stoğu raf bazında yöneten sistemin dili. Arayüz Türkçe, kod İngilizce olduğu için her terimin kodda kullanılan İngilizce karşılığı parantez içinde verilir.

## Ürün ve eşdeğerlik

**Stok Kartı** (Product):
Bir ürünün markaya özgü kaydı; bir **Ana Kod**, bir **Marka** ve bir **Tam Kod** taşır.
_Avoid_: ürün detayı, varyant, malzeme kartı

**Ana Kod** (Base code):
Ürünü markadan bağımsız tanımlayan kod; ölçüler ve teknik özellikler bu kodda bir kez tutulur (ör. `6004`, `SPC 5300 Lw`).
_Avoid_: ürün kodu, seri

**Tam Kod** (Designation):
**Stok Kartı**'nın eklerle birlikte yazılmış kodu (ör. `6004 ZZ C3`).
_Avoid_: ürün adı, açıklama

**İç Kod** (Internal code):
Sistemin her **Stok Kartı**'na verdiği, kategori önekli benzersiz kod (ör. `RLM-000123`).
_Avoid_: stok kodu, SKU

**Marka** (Brand):
**Stok Kartı**'nın üreticisi; fiyat ve kalite farkı yüzünden aynı ürünün her markası ayrı bir **Stok Kartı**'dır.

**Ek Kod** (Affix):
**Ana Kod**'un önüne (önek) veya arkasına (sonek) gelen ve ürünün bir özelliğini belirten kod parçası (ör. `2RS`, `ZZ`, `C3`).
_Avoid_: suffix, varyasyon kodu

**Ek Kod Sözlüğü** (Affix dictionary):
Her **Ek Kod**'un hangi ürün grubunda, hangi konumda ve hangi **Marka**'da ne anlama geldiğini ve hangi **Eşdeğerlik Sınıfı**'na girdiğini tutan tablo.

**Eşdeğerlik Sınıfı** (Equivalence class):
Farklı yazılsa da aynı anlama gelen **Ek Kod**'ların ortak adı (ör. `2RS`, `DDU`, `LLU` → MUHUR-2).

**Belirleyici Ek** (Determining affix):
Ürünün kendisini değiştirdiği için **Eşdeğer**liği etkileyen **Ek Kod** (ör. `C3`, `ZZ`).

**Nötr Ek** (Neutral affix):
**Eşdeğer**liği etkilemeyen **Ek Kod** (ör. gres ve kafes ekleri, `G100`).

**Tanımsız Ek** (Unclassified affix):
**Ek Kod Sözlüğü**'nde karşılığı olmadığı için bir **Stok Kartı**'nın **Eşdeğer**liğini belirsiz bırakan ek.

**Ana Kod Eşi** (Base code alias):
Farklı yazılan ama aynı ürünü gösteren **Ana Kod**lar (ör. `6806` = `61806`); koşullu eşte iki kod yalnızca **Koşullu Eşdeğer** sayılır (ör. `3206` ~ `5206`).

**Eşdeğer** (Equivalent):
**Ana Kod**'u ve **Belirleyici Ek**lerinin anlamı aynı olduğu için birbirinin yerine satılabilen **Stok Kartı**'ları.
_Avoid_: muadil, alternatif

**Koşullu Eşdeğer** (Conditional equivalent):
Genelde yerine kullanılabilen ama kullanım koşuluna dikkat isteyen **Stok Kartı** (ör. temassız keçeli `2RSL` ile `2RS`).

**Eşdeğer Grubu** (Equivalence group):
**Ek Kod** mantığı olmayan ürünler (gres, kaplin…) için yöneticinin elle kurduğu, içindeki **Stok Kartı**'ları **Eşdeğer** sayılan grup. Raporlarda ve talep toplamada "eşdeğer grup" denince aynı **Eşdeğerlik Anahtarı**'na ya da aynı elle gruba giren kartlar kastedilir; **Koşullu Eşdeğer**ler katılmaz.
_Avoid_: muadil grubu

**Eşdeğerlik Anahtarı** (Equivalence key):
Bir **Stok Kartı**'nın **Tam Kod**'undan hesaplanan değer: kanonik **Ana Kod** ile **Belirleyici Ek**lerin **Eşdeğerlik Sınıfı**'ndan oluşur (ör. `6204|MUHUR-2`). Aynı kök kategoride anahtarı aynı olan kartlar **Eşdeğer**dir.
_Avoid_: eşdeğer kodu, muadil anahtarı

**Seri Öneki** (Series prefix):
**Ana Kod**'un parçası olan harfli seri (ör. `NU 206`, `UC 205`, `SN 510`). **Ek Kod** gibi sözlükte durur ama **Eşdeğer**liği değiştirmez.

**Ayrıştırma Durumu** (Parse status):
Bir **Stok Kartı**'nın **Tam Kod**'unun okunma sonucu. Dört değer alır:
- Bekliyor: kart henüz hesaplanmadı.
- Ayrıştı: kod okundu, anahtar hesaplandı.
- Belirsiz: kodda bir **Tanımsız Ek** var ya da kod iki farklı biçimde okunabiliyor. Kart yalnızca kart istisnasıyla eşleşir.
- Elle: kart, eşdeğerliği elle tutulan bir kategoride ya da **Ana Kod**'u elle seçilmiş.

**Okuma** (Reading):
Ayırıcısız yazılmış bir kodun **Ana Kod** ile **Ek Kod**lara bölünme biçimlerinden biri. `6082RS` iki biçimde okunur: `608 · 2RS` ve `6082 · RS`. Arama, kart önizlemesi ve **Belirsiz** kartın eşdeğerleri her okumayı ayrı ve etiketli bir grup olarak gösterir. Kart iki okumalı kaldıkça **Belirsiz**dir. Gruplarda "Olası" olarak görünür, kesin **Eşdeğer**lerden ayrı tutulur.
_Avoid_: yorum, varyant

**Kayış Profili** (Belt profile):
V kayışın kesit tipi (ör. `B`, `BX`, `SPC`); üst genişliği, düz ya da dişli yapısı ve varsayılan **Uzunluk Tipi** ile tanımlanır.

**Uzunluk Tipi** (Length type):
Kayış uzunluğunun ölçüldüğü referans: iç (Li), etkin (Lw/Ld) veya dış (La).

**Kod Şeması** (Code scheme):
Bir kategorinin **Ana Kod**'larının nasıl yazılıp ayrıştırıldığını belirleyen ayar: Standart (serbest kod) veya Kayış (profil, uzunluk ve **Uzunluk Tipi**'nden oluşan kod, ör. `SPC 5300 Lw`); alt kategoriye geçmez, kategoride **Ana Kod** varken değişmez.

## Stok ve yerleşim

**Firma Bilgileri** (Company profile, `CompanyDetails`, öbür modüller için `ICompanyProfile`):
İşletmenin kendi adı, adresi, iletişim ve vergi bilgileri ile logosu; tektir. Yönetici yazar, giriş yapmış herkes okur. Logo üst çubukta (logo yoksa orada "Otomasyon" yazar), ad ve logo firma adını taşıyan kâğıtların başında, ayrıca adres ve vergi bilgileriyle **Teklif** PDF'inde durur; `Organization:CompanyName` ayarı yalnız ilk açılışın adını verir (ADR 0033).
_Avoid_: cari kartı, şirket ayarları

**Lokasyon** (Branch):
Stok tutulan fiziksel yer; Mağaza (Merkez) veya Depo.
_Avoid_: şube, warehouse

**Raf** (Bin):
Bir **Lokasyon** içinde kodla adreslenen stok yeri (ör. `AB01`).
_Avoid_: göz, adres, shelf

**Raf Etiketi** (Bin label):
Bir **Raf**'ı ya da **Alan**'ı gösteren, QR'lı basılı etiket. QR içeriği `B:<lokasyon kodu>:<raf kodu>` (ör. `B:MAGAZA:AB01`); üzerinde lokasyon kodu ve büyük harfle raf kodu yazar. **Yoldaki** sanal olduğundan etiketi yoktur. **Tara** bu etiketi okutunca rafın içeriğini **Raf Sorgula**'da açar.
_Avoid_: barkod, raf barkodu

**Alan** (Area):
Raf olmayan ama stok tutan özel yer: **Gelenler**, **Gidecekler**, **Ayrılanlar**, **Hasarlı**, **Yoldaki**.

**Gelenler** (Incoming):
Kontrolü bitmiş, raflanmayı bekleyen malın durduğu **Alan**. **Sayım**ı yapılabilir ve toplarken **Bulunamadı işareti** konabilir.
_Avoid_: bekleme alanı

**Gidecekler** (Outgoing):
**Lokasyon**'dan çıkmaya hazır, her biri bir **Müşteri Siparişi**'ne veya **Transfer**'e bağlı malın durduğu **Alan**. Mal buraya **Toplama** ya da **Depoya gönder** ile girer; **Bağlı transfer**'in malı hedefte **Teslim al** ile doğrudan siparişin Gidecekler'ine girer. Sipariş malı **Teslim** edilir, transfer malı **Araç çıktı** ile yola geçer, ikisi de rafa geri alınabilir. İptal ya da azaltma malı buradan çıkarmaz: artık istenmeyen kısım **Rafa geri alınacak** olarak bekler. Aynı adlı ekran (`/gidecekler`) teslim bekleyen belgeleri ve transferleri listeler; **Dağıtım listesi** buradan yapılır.

**Ayrılanlar** (Reserved):
**Müşteri Siparişi**'ne bağlı, müşteri için kenara konmuş malın durduğu **Alan** (**Ayırma**'lar ve ayırmadan dönüşen **Sipariş**'ler). İptal edilen ya da azaltılan **Sipariş**'in istenmeyen malı rafa konana kadar burada kalır (**Rafa geri alınacak**).

**Hasarlı** (Damaged):
Satılamayan malın, fire, iade ya da rafa dönüş kararı verilene kadar durduğu **Alan**. **Tutulan mal** da burada, mal kabulüne bağlı durur.
_Avoid_: bozuk alanı

**Yoldaki** (In transit):
**Lokasyon**lar arasında araçta olan malı gösteren sanal **Alan**. Mal burada **Transfer**'ine bağlı durur ve teslim alınana kadar gönderen **Lokasyon**'undur.

**Tutulan mal** (Held goods):
Bir **Mal Kabul**'de karar bekleyen mal (hasarlı, sağlam fazla, iade edilecek): **Hasarlı**'da o mal kabule bağlı durur. Satılamaz, ayrılamaz, raflanamaz; fire, rafa dönüş, muhafaza değişikliği ve Raf Taşı onu göremez ("MK-000001 · karar bekliyor"). Yalnız **Uyuşmazlık** kararı ya da mal kabulün iptali çıkarır.
_Avoid_: karantina, bloke stok

**Kontrolde** (In control):
Kontrolü tamamlanmamış **Mal Kabul** satırlarındaki miktar: sayılmışsa sağlam + hasarlı, sayılmamışsa belgedeki miktar. Stok değildir ve **Satılabilir Stok**'a katılmaz; **Bakiye**'den değil açık belgelerden hesaplanır.

**Tedarikte** (On order):
Satın alınmış ama henüz gelmemiş miktar; bir **Alan** değildir ve stok sayılmaz.

**Muhafaza Durumu** (Storage condition):
Malın ambalaj ve koruma hali (Kutulu, Açık, Poşetli…); stok kaydının parçasıdır ve tüketim önceliğini belirler. Takip edilmeyen kategorilerde (gres, kayış…) mal **Belirtilmemiş** durumdadır.
_Avoid_: ambalaj, paketleme

**Parti** (Batch):
Aynı girişle gelen ve aynı **Giriş Tarihi**'ni, tedarikçiyi, kaynak belgeyi, alış fiyatını ve varsa **Lot Numarası**'nı taşıyan stok miktarı; alış maliyeti temel birim başınadır ve sonradan yalnız **Fiyat Düzeltmesi**yle değişir (geçerli maliyet: son düzeltme, yoksa girişte yazılan); farklı tedarikçiden gelen mal hiçbir zaman aynı **Parti**'ye girmez, böylece satılan mal tedarikçisine kadar izlenir. Alış girişinde tedarikçi zorunludur (açılış stoğu ve sayım fazlasında yoktur); **Parti** açıldıktan sonra değiştirilemez.
_Avoid_: lot

**Fiyat Düzeltmesi** (Cost correction):
Bir **Parti**'nin alış fiyatını sonradan yazan, yalnız eklenen kayıt: yeni ve eski değer, kim, ne zaman. Boş fiyat maliyet görme izniyle bir kez doldurulur; yazılmış fiyatı yalnız değiştirme izni olan (başlangıçta yalnız Yönetici) değiştirir. **Parti** ve **Hareket** güncellenmez; raporlar geçerli maliyeti gösterir.
_Avoid_: fiyat güncelleme

**Genel Kur** (General rate, `GeneralRate`):
Yöneticinin girdiği, 1 USD ya da 1 EUR'nun kaç TL olduğu; yalnız eklenir, para biriminin son yazılanı geçerlidir. Kur yazılan yerlerde **öneridir**: "Kullan"a basılmadan siparişe ya da satışa yazılmaz, hiçbir tutarı çevirmez. Bugün girilmemişse "bugünün kuru değil" diye uyarır (ADR 0032). Giren ekran "Genel Kur"dur.
_Avoid_: günlük kur, sistem kuru, TCMB kuru

**Giriş Tarihi** (Receipt date):
Malın işletmeye kabul edildiği tarih; ilk giren ilk çıkar (FIFO) bu tarihe göre uygulanır. Açılış stoğu dosyasında hücresi boş satırlara **Açılış Tarihi** yazılır.
_Avoid_: üretim tarihi

**Satılabilir Stok** (Available stock):
Raflar ve **Gelenler**'deki miktardan **Tahsis**'in düşülmüş hali (`AvailableStock`): Satılabilir = Raf + Gelenler − tahsis. Ürün ve lokasyon bütünü için hesaplanır.

**Tahsis** (Allocation):
Bir **Sipariş**'e yazılmış ama henüz raftan alınmamış miktar; **Satılabilir Stok**'tan düşülür. Stok hareketi değildir: raf, parti ve **Muhafaza Durumu** seçmez. **Bağlı transfer** açılırken miktarı gönderen lokasyonda transfere tahsis edilir. Lokasyondaki Raf + Gelenler'i hiçbir zaman aşmaz. Gelen mal kendiliğinden tahsis edilmez.

**Tahsisli** (Allocated):
Bir ürünün bir **Lokasyon**'da açık **Sipariş**'lere tahsis edilmiş toplamı, başka lokasyondaki siparişler için oradan çıkacak **Bağlı transfer**'lerinki dahil (`Allocated`, `ProductAllocations`); arama, **Raf Sorgula** ve **Stok Durumu** gösterir. **Alım Önerisi**'ndeki Tahsisli daha düşük olabilir: siparişin artık ihtiyaç duymadığı, transferin hâlâ tuttuğu miktar düşülür.

**Bekleyen** (Waiting):
**Sipariş** satırının henüz karşılanmamış miktarı: istenen − teslim edilen − belge **Alan**'ındaki − tahsisli − **Bağlı transfer** ile gelecek olan. Stok yetmeyen sipariş de kaydedilir; bekleyen mal gelince uyarılır.

**Eldeki** (On hand, `OnHand`):
**İkmal Önerisi**'nde ve **Min Altı / Maks Üstü**'nde bir ürünün bir **Lokasyon**'da min/maks ile karşılaştırılan miktarı: **Satılabilir Stok** + Yolda + İstenen. Yolda (`OnTheWay`): bu lokasyona gelen Yolda durumundaki **Transfer**'lerin **Yoldaki**'de duran malı (karar bekleyen eksik ve "Sevke ekle" ile eklenen fazla dahil). İstenen (`Requested`): bu lokasyona Hazırlanıyor durumundaki transferlerin satır miktarı; bunun **Gidecekler**'e toplanmış kısmı ayrıca eklenmez. Lokasyonun kendi **Ayrılanlar**, **Gidecekler** ve **Hasarlı** malı, **Kontrolde**, **Bekleyen** sipariş miktarı ve oradan çıkacak açık transferler sayılmaz. **Bağlı transfer**'in malı müşterinindir ve sayılmaz; yalnız siparişin artık istemediği fazlası sayılır. **Alım Önerisi**'nin eldeki tanımı bundan farklıdır.

**Gönderende boşta** (Free at the source, `Free`):
**İkmal Önerisi**'nde gönderen **Lokasyon**'un yeni bir transfere verebileceği miktar: **Satılabilir Stok** eksi o lokasyondan çıkan Hazırlanıyor durumundaki **Transfer**'lerin henüz toplanmamış miktarı; sıfırın altına inmez. **Bağlı transfer**'in miktarı ayrıca düşülmez: tahsisi Satılabilir'den zaten düşmüştür. Gönderenin kendi min'i korunmaz.
_Avoid_: depoda boşta (gönderen mağaza da olabilir)

**Tahsisi aşma** (Allocation override):
Tahsisli malı satışta, iç kullanımda ya da ayırmada kullanma (`Inventory.Allocation.Override`, başlangıçta Şube Sorumlusu ve Yönetici). Siparişin tahsisi budanır (`AllocationTrimmed`), eksik kalan bekler. Fire, hasarlıya alma, sayım eksiği ve geri alma izin aramadan budar.

**Hareket** (Stock movement):
Stoğu değiştiren ve sonradan değiştirilemeyen kayıt; hata ancak ters **Hareket**le düzeltilir.

**Lot Numarası** (Lot number):
Üreticinin malın üzerine yazdığı parti numarası; rulmanda girişte isteğe bağlı yazılır, zorunlu değildir. **Parti** ile karıştırılmaz.

**Bakiye** (Stock balance):
Bir **Stok Kartı**'nın bir **Raf** ya da **Alan**'da, bir **Parti** ve **Muhafaza Durumu**'nda (belge alanlarında, ve **Tutulan mal** için **Hasarlı**'da, bir belgeye bağlı) duran miktarı; temel birimdedir ve hiçbir zaman eksiye düşmez.

**Ters Hareket** (Reversal):
Yanlış bir **Hareket**'i geri alan, kaynağı ve hedefi yer değiştirmiş **Hareket**; bir **Hareket** yalnızca bir kez ters çevrilir. Hareket Geçmişi'ndeki "Geri al" düğmesiyle yazılır (`MovementKind.Reversal`, tür adı "Ters hareket"); ters hareketin tersi alınmaz. **Mal Kabul** hareketleri buradan geri alınmaz; belge ekranından geri alınır. **Transfer** hareketleri (araç çıktı, teslim alma, gönderende kalan, kayıp, transferden rafa geri alma) da geri alınmaz; transfer ekranından düzeltilir.

**Gerekçe** (Reason):
Fire, Raf Düzelt, Hasarlıya al ve düzeltme girişi gibi işlemlerde seçilen neden; işleme göre ayrı listelerden seçilir ve Tanımlar › Gerekçeler'den düzenlenir. **Hareket**'e gerekçenin adı (varsa notuyla: "Diğer: kırık kutu") yazılır; gerekçeyi sonradan değiştirmek ya da pasife almak eski kayıtları değiştirmez.
_Avoid_: sebep, açıklama

**Ters hareket gerekçesi** (Reversal reason, kapsam `StockReasonScope.Reversal`):
**Geri al**'da, **Mal Kabul** iptalinde ve uyuşmazlık kararını geri almada seçilen gerekçe: "Yanlış girildi", "Mükerrer kayıt" ya da açıklaması zorunlu "Diğer".

**Sayım Kilidi** (Count lock):
**Sayım** başlayınca sayılan **Raf**a ya da **Alan**a konan kilit. Rafta onay ya da iptale kadar (Onay bekliyorken de) sürer; **Gelenler** ve **Hasarlı**'da yalnız sayılırken sürer. Kilitli yerden mal çıkamaz, oraya mal konamaz (ayar: `Inventory:CountLock:BlocksEntry`, varsayılan açık); raf pasife alınamaz ve silinemez. Yalnız sayımın kendi farkı kilitten geçer; rafta onay, farkı yazarken kilidi aynı anda kaldırır (ADR 0010, 0023).

## Belgeler ve işlemler

**Cari** (Party):
Müşteri, **Aday** ya da tedarikçi olabilen firma veya kişi kaydı; tedarikçi aynı zamanda müşteri ya da aday olabilir.
_Avoid_: müşteri kartı, tedarikçi kartı

**Cari Detayları** (Party details):
Bir **Cari**'nin VKN/TCKN, vergi dairesi, telefon, e-posta ve adresi; KVKK kapsamında kişisel veri olduğu için yalnızca ayrı bir **İzin**le görülür ve aranır.

**Mal Kabul** (Goods receipt):
Tedarikçiden bir **Lokasyon**'a gelen malın sayılıp kontrol edildiği belge; koduyla (`MK-000001`) anılır. Satırlar temel birimdedir. Kontrol tamamlanınca sağlam mal **Gelenler**'e, hasarlı ve fazla mal **Hasarlı**'ya (**Tutulan mal**) girer; öncesinde stok değişmez. **Giriş Tarihi** malın geldiği gündür. Durumlar: "Geldi – kontrol bekliyor", "Kontrol tamamlandı", "İptal edildi"; kontrolü bitmiş belge "Uyuşmazlık var", "İade bekliyor" ya da "Kapandı" diye görünür. Kapanış ayrı bir durum değildir: açık ya da iade bekleyen **Uyuşmazlık** kalmayınca belge kapanır. Belge silinmez, gerekçeyle iptal edilir.
_Avoid_: mal girişi fişi, irsaliye

**Uyuşmazlık** (Discrepancy):
Belgedeki miktarla sayılan miktar arasındaki eksik, fazla ya da hasarlı fark; kontrol tamamlanınca açılır ve kararı miktarın tamamı için verilir. Dört durumu vardır: Karar bekliyor, İade edilecek, Onaylandı, Tedarikçiye verildi (mal kabul iptal edilince kayıt Geçersiz olur). Eksik onaylanır; fazla onaylanınca **Gelenler**'e, hasarlı onaylanınca belgesiz **Hasarlı**'ya geçer; iade edilecek mal tedarikçiye verildiği gün stoktan düşer. Kararı **sorumlu** verir: bu bir kişi alanı değil **Mal Kabul › Onayla** iznidir (başlangıçta Şube Sorumlusu).

**Raflama Listesi** (Putaway list):
**Gelenler**'deki malın hangi **Raf**lara konacağını öneren, çalışanın gerçekleşeni girdiği liste; koduyla (`RL-000001`) anılır. Stok yazmaz, ayırmaz, kilitlemez; raflama, listeye bağlı bir Gelenler → **Raf** **Hareket**'idir. Kapanış türleri (`PutawayCloseKind`): bütün satırlar raflandı (raflama geri alınınca yeniden açılır), gerekçeyle "Listeyi kapat", ya da kalan satırların **Gelenler**'de malı kalmadı.

**Raflandı** (Shelved):
Bir **Mal Kabul**'ün partileriyle **Gelenler**'e giren maldan orada hiç kalmaması. Saklanmaz, türetilir (`ShelvingState`) ve **Raflama Listesi**'ne bakmaz: mal satışla ya da başka yoldan çıkınca da görünür.

**Toplama Listesi** (Pick list):
Bir çıkış için hangi **Raf**tan, hangi **Parti**'den ne kadar alınacağını öneren ve çalışanın değiştirebildiği liste; koduyla (`TL-000001`) anılır. Stok yazmaz, ayırmaz, kilitlemez. **Sipariş**'in **Tahsis**li miktarı ya da **Transfer**'in Gidecekler'de henüz olmayan miktarı (**Bağlı transfer**'de tahsisli miktarı) için açılır; kaynağın aynı anda tek açık listesi olur. Kapanış türleri (`PickCloseKind`): bütün satırlar toplandı, gerekçeyle "Listeyi kapat" (yeniden açılmaz), ya da alınacak bir şey kalmadı. Satırında mal rafta yoksa **Bulunamadı işareti** konur.
_Avoid_: picklist

**Toplama** (Pick, `MovementKind.Pick`):
Malın **Raf** ya da **Gelenler**'den **Gidecekler**'e siparişe ya da transfere bağlı alınması. Siparişte **Tahsis**'ten düşer; önerilenden başka raftan ya da başka miktarda yapılabilir.
_Avoid_: picking (arayüzde)

**Müşteri Siparişi** (Customer order):
Bir müşteri için ayrılan ya da hazırlanan ürünleri tutan belge (`CustomerOrder`); türü **Ayırma** veya **Sipariş**'tir (`CustomerOrderType`). Koduyla (`MS-000001`) anılır; T2 öncesi ayırmalar `AYR-` numarasını korur. Önceliği Normal ya da Acil'dir (`OrderPriority`); Acil'in tahsisi en son budanır.

**Ayırma** (Reservation):
Müşterisi belli ama satışı yapılmamış, **Ayrılanlar**'da bekleyen **Müşteri Siparişi**; koduyla (`MS-000001`; eskileri `AYR-000001`) anılır. Sonradan ürün eklenebilir; mal ya **Teslim** edilir ya da rafa geri alınır. Tek tıkla **Sipariş**'e dönüşür (tek yön; numara aynı kalır). İçinde mal kalmayınca kapanır, **Ayırma Süresi** dolunca kendiliğinden düşmez.
_Avoid_: rezervasyon

**Ayırma Süresi** (Reservation expiry):
Bir **Ayırma**'nın son günü; varsayılan açılış gününden 7 gün sonradır, ayırma başına değiştirilir ve yalnız ileri alınır. Son gün geçince ayırma "süresi doldu" diye uyarılır ama mal **Ayrılanlar**'da kalır.
_Avoid_: rezervasyon süresi, vade

**Sipariş** (Order):
İstenen miktarları satırlarında tutan **Müşteri Siparişi** (`CustomerOrderType.Order`): mal rafta kalır, eldeki kadarı **Tahsis** edilir, kalanı **Bekleyen** durur. İsteğe bağlı teslim tarihi vardır; geçince uyarılır. Mal **Toplama** ile **Gidecekler**'e alınıp oradan ya da tezgahta raftan doğrudan **Teslim** edilir; istenenden fazlası hiçbir yoldan teslim edilmez. İptal ve miktar azaltma toplanmış malı taşımaz; iptal edilen sipariş, malı **Rafa geri alınacak** olarak rafa dönene kadar açık kalır. İptal edilmiş sipariş yeniden açılmaz.

**Teslim** (Delivery):
**Müşteri Siparişi**'ndeki malın müşteriye verilmesi; teslim edilen miktar satış olarak stoktan düşer. Kısmi olabilir; kalan belgeye bağlı durur. Teslim ederken fiyat girilmez, belgedeki fiyat yazılır. Her teslim bir **Teslim Fişi** alır.

**Teslim Fişi** (Delivery note, `DeliveryNote`):
Bir **Teslim**'in ya da tezgah satışının numaralı kaydı (`TF-000001`); müşteri ve isteğe bağlı **Teslim alan** taşır. Ürün ve miktar **Hareket**'ten, fiyat geçerli satış fiyatından okunur. Silinmez; hareketi geri alınınca "İptal edildi" görünür. Fatura ya da irsaliye değildir.
_Avoid_: irsaliye, sevk fişi (o **Transfer** içindir)

**Teslim alan** (Received by):
Malı fiilen alan kişinin adı; isteğe bağlıdır ve yalnız **Teslim Fişi**'nde durur.

**Rafa geri alınacak** (Put back, `PutBack`, `PutBackService`):
**Ayrılanlar** ya da **Gidecekler**'de durup belgesinin artık istemediği mal: iptal edilen **Sipariş**'in malı, azaltılanın fazlası ve siparişi iptal edilmiş **Bağlı transfer**'in depoda toplanmış malı. Saklanmaz, hesaplanır. **Rafa Geri Al** ekranında (`/rafa-geri-al`) çalışan malı rafa koyup onaylayınca raf kaydı yazılır; o ana kadar satılabilir değildir. Sistem malın toplandığı rafı önerir; parti korunur, **Muhafaza Durumu** değiştirilebilir. Teslim edilemeyip siparişi süren mal buraya girmez.
_Avoid_: iade (müşteriden dönen mal değildir), iptal listesi

**Dağıtım listesi** (Distribution list, `DistributionList`):
Bir aracın dağıtacağı **Sipariş**'lerin numaralı, yazdırılan listesi (`DL-000001`): tek **Lokasyon**, en çok 50 sipariş ve her birinin yazıldığı andaki malı; adres, telefon ve imza yeri basılır, fiyat basılmaz. Stok ve satış yazmaz, mal tutmaz; araç ve şoför kaydı değildir. Bir sipariş aynı anda tek açık listededir. Dönüşte "Seçilenleri teslim et" sipariş başına bir **Teslim** yazar. Sipariş başına durum (Teslim edildi, Kısmen teslim edildi, Teslim edilmedi, İptal edildi) **Teslim Fişi**'lerinden hesaplanır. Her siparişi bitince kendiliğinden ya da "Listeyi kapat" ile kapanır; kapalı liste değişmez ve sonradan silinebilir.
_Avoid_: sevk fişi (o **Transfer** içindir), irsaliye

**Satış Fiyatı Düzeltmesi** (Sale price correction):
Yazılmış bir satışın ya da **Teslim**'in fiyatını sonradan yazan, yalnız eklenen kayıt; **Hareket** başına ürün için, temel birim fiyatıdır. Geçerli satış fiyatı son fiyat düzeltmesidir. Boş fiyatı fiyat gören doldurur; yazılmış fiyatı `Inventory.Price.Change` (başlangıçta Şube Sorumlusu ve Yönetici) değiştirir. **Kur gir**, bir **Teslim Fişi**'nin dövizli satırlarına fatura günündeki kuru toplu yazar: (`SetSlipRatesRequest`) ürün ve para birimi başına fiyatsız bir **kur kaydı** (`RateOnly`) ekler; fiyat ve tutar hiç değişmez. Geçerli kur, geçerli fiyattan sonra yazılmış son kur kaydıdır, yoksa fiyatla yazılan kurdur. Kursuz dövizli fiyat "Kur yok" görünür.
_Avoid_: fiyat güncelleme

**Transfer**:
Malın bir **Lokasyon**'dan diğerine **Yoldaki** üzerinden taşınması ve bunun belgesi (`TR-000001`): Hazırlanıyor → Yolda → Teslim alındı, ya da İptal (`TransferStatus`). Yolda eksik kalan mala gönderen karar verir: bulundu (teslim alınır), gönderende kalmış ya da kayıp. Fazla çıkan malı alıcı bildirir; gönderen "Sevke ekle" ya da "Reddet" der.

**Bağlı transfer** (Bound transfer, `Transfer.OrderId`):
Bir **Sipariş** için başka **Lokasyon**'dan mal getiren **Transfer**. Açılırken miktarı gönderende **Tahsis** edilir; mal hedefte siparişin ihtiyacı kadar **Gidecekler**'e, fazlası **Gelenler**'e girer. Bir siparişin birden çok bağlı transferi olabilir; bağ sonradan çözülmez. Siparişte gelecek miktar (**Bağlı**, `Coming`) saklanmaz, hesaplanır ve sipariş sayfasında "Yolda/istenen" diye görünür.

**Depodan getir** (Fetch):
Bir müşterinin malını başka **Lokasyon**'dan **Bağlı transfer** ile istemek: sipariş sayfasında siparişin **Bekleyen** miktarı için; tezgahta (`/depodan-getir`, Stok Çıkış ve ürün penceresinden) Acil **Sipariş**, transfer ve deponun **Toplama Listesi** tek basışta. Toplanmamış istek "İsteği geri çek" ile bırakılır.

**Teslim al ve teslim et**:
Yoldaki malı tezgahta tek basışta almak ve müşteriye vermek: önce **Teslim al**, sonra siparişe giren miktarın **Teslim**'i; iki ayrı belgedir.

**Perakende** (Retail customer):
Ad vermeyen müşterinin carisi. Kurulumla açılır, sıradan bir müşteri kartıdır ve adı değiştirilebilir; pasife alınırsa tezgahtaki düğmesi görünmez. Satışta ve siparişte müşteri zorunludur; müşterisiz satış yoktur.

**Depoya gönder** (Send incoming, `SendIncoming`):
**Gelenler**'deki malı tek adımda yeni bir **Transfer** açıp **Gidecekler**'e almak; **Toplama Listesi** açılmaz. Bir **Mal Kabul**'ün listesinden yalnız o kabulün malı gider.

**Araç çıktı** (Dispatch, `TransferDispatch`):
Transferin **Gidecekler**'deki malının **Yoldaki**'ye geçmesi.

**Sevk Fişi** (Dispatch slip, `TransferDispatchSlip`):
Bir aracın götürdüğünün numaralı, yazdırılan kaydı (`SF-000001`): nereden, nereye, ürün ve miktar, imza yerleri. Her **Araç çıktı** ve her "Sevke ekle" bir fiş alır. Fiyat ve raf taşımaz; silinmez.
_Avoid_: irsaliye, teslim fişi (o **Teslim** içindir)

**Teslim al** (Receive, `TransferReceipt`):
Hedef **Lokasyon**'un yoldaki malı kendi **Gelenler**'ine alması; kısmi olabilir.
_Avoid_: mal kabul (o tedarikçiden gelen mal içindir)

**İkmal** (Replenishment):
Mağazada azalan ürünlerin depodan **Transfer**le tamamlanması. Ekran lokasyon türünü zorlamaz: gönderen ve teslim alan herhangi iki **Lokasyon** olabilir.

**İkmal Önerisi** (Replenishment suggestion, `ReplenishmentList`):
Teslim alan **Lokasyon**'da **Eldeki**'si min'in altında kalan ve gönderende boşta malı olan ürünlerin, gönderilecek miktarla listesi (`/ikmal`). Miktar maks'a (yoksa min'e) tamamlar ve **Gönderende boşta**'yı aşmaz; tam sayılı birimde yukarı yuvarlanır. Pasif ve seri takipli kart önerilmez. Her okumada hesaplanır ve stok yazmaz; miktarlar değiştirilebilir ve seçilen satırlar tek **Transfer** olur.

**Sayım** (Count):
Bir **Raf**ın, **Gelenler**'in ya da **Hasarlı**'nın sistem miktarı gösterilmeden sayılması; koduyla (`SAY-000001`) anılır. Sayan orada bulduğunu girer; listede olmayan ürün 0 sayılır. Fark yoksa sayım bitirilince kapanır. Fark varsa onaya düşer; onaylanınca **Sayım Farkı** sayımın belgesiyle **Hareket**e dönüşür. **Alan** sayımında fark bitirildiği ana göre saklanır ve alan onay beklerken açıktır (ADR 0010, 0023).
_Avoid_: envanter (sayım anlamında)

**Tam Sayım** (Full count, `CountRound`):
Bir **Lokasyon**'un bütün **Raf**larının, **Gelenler** ve **Hasarlı**'sının satış sürerken sayılması; koduyla (`TS-000001`) anılır. **Sayım**ların üstünde ince bir kayıttır: kilit koymaz, stok yazmaz; lokasyonda tek açık tam sayım olur. Yer durumları (`CountRoundPlaceState`): Sayılmadı, Sayılıyor, Onay bekliyor, Eski sayım onay bekliyor, Sayıldı. Bitirilince yerler saklanır (`CountRoundShelf`); sayılmayanın stoğu değişmez. **Ayrılanlar** ve **Gidecekler** sayılmaz, gözle kontrol edilir (ADR 0023).
_Avoid_: envanter, sayım oturumu (arayüzde)

**Sayım Farkı** (Count difference):
Bir **Sayım**da ürün ve muhafaza durumu başına sayılan ile sistem miktarı arasındaki fark (sayılan − sistem); "Eksik 2" ya da "Fazla 1" diye yazılır. Onaylanmadıkça stoğu değiştirmez. Eksik, **Parti**lerden akıllı seçim sırasıyla düşer; fazla, tedarikçisiz yeni bir **Parti** açar. Onaylanan farklar Sayım Farkları raporunda görünür.

**Sayım Görevi** (Count task, `CountTask`):
Toplamada **Bulunamadı işareti** konan bir **Raf**ın ya da **Gelenler**'in sayılması için açılan iş; rafta tek açık görev olur. Açık görevi olan **Raf** her öneride sona düşer. Kapanış türleri (`CountTaskCloseKind`): sayıldı (rafın onaylanan her **Sayım**ı; **Gelenler**'de yalnız görev sayım bitmeden açıldıysa), geri alındı (canlı işaret kalmadı), raf pasife alındı. Elle kapatılmaz. **Sayım** değildir: rafı kilitlemez.

**Bulunamadı işareti** (Shelf miss, `ShelfMiss`):
Toplarken malın **Raf**ta ya da **Gelenler**'de olmadığını söyleyen kayıt; stoğu değiştirmez. O raftan mal alındıysa **Eksik**, alınmadıysa **Bulunamadı** diye görünür.
_Avoid_: eksik bildirimi, stok düzeltme

## CRM ve teklif

**Aday** (Candidate, `Party.IsCandidate`):
Henüz müşteri olmayan, teklif verilebilen **Cari**; ekranda "Aday müşteri". Aynı zamanda tedarikçi olabilir, aynı anda müşteri olamaz; satış ve siparişte seçilemez. Elle, "Müşteriye çevir" ile ya da tekliften açılan ilk siparişle müşteri olur; müşteri olmuş bir cari, müşteriliği kaldırılsa da bir daha aday olmaz (`Party.WasCustomer`).
_Avoid_: potansiyel müşteri, lead

**Firma Kartı** (Company card, `PartyCardPage`, `/cari-kartlar/{id}`):
Bir **Cari**'nin sayfası: başlık bilgileri, **İlgili Kişi**'ler, **Aktivite**'ler, **Teklif**'ler ve **Müşteri İskontosu** ("İskontolar"). Her bölüm kendi görme izniyle görünür.
_Avoid_: müşteri kartı

**İlgili Kişi** (Contact, `Contact`):
Bir **Cari**'de görüşülen kişi: adı, görevi, telefonları, e-postası, notu. Telefon, e-posta ve not ayrı **İzin**le görülür. Silinmez, pasife alınır.
_Avoid_: yetkili, kontak

**Aktivite** (Activity, `Activity`, türü `ActivityKind`):
Bir **Cari** ile olanın elle yazılan kaydı: Telefon, Ziyaret, E-posta ya da Not; zamanı, isteğe bağlı **İlgili Kişi**'si ve metni vardır. Olmuş şeyi anlatır; görev ya da hatırlatma değildir.
_Avoid_: görev (**Sayım Görevi** başkadır), hatırlatma

**Teklif** (Quote, `Quote`):
Bir müşteriye ya da **Aday**'a verilen fiyat belgesi (`TK-000001`). Fiyatlar KDV hariçtir, para birimi satır başınadır, bağlayıcı kur yoktur ve stok ayırmaz. Seçilen satırlar **Sipariş**'e çevrilir. Durumu hesaplanır: Taslak, Gönderildi, Süresi doldu, Kısmen siparişe döndü, Siparişe döndü, Kaybedildi, Kapatıldı. Silinmez.
_Avoid_: proforma

**Teklif Satırı** (Quote line, `QuoteLine`):
**Teklif**'in bir kalemi: **Stok Kartı** ya da serbest metin; açıklama, miktar, birim, liste fiyatı, iskonto yüzdesi, net fiyat, para birimi, KDV oranı ve teslim bilgisi. Serbest satır siparişe giderken bir karta bağlanır.

**Müşteri İskontosu** (Customer discount, `CustomerDiscount`):
Bir müşterinin ya da **Aday**'ın teklif satırına kendiliğinden gelen yüzdesi: bir genel yüzde ("Genel iskonto"), isteğe bağlı marka ve kategori istisnaları (`CustomerDiscountException`). Önce marka, sonra kartın kategorisi, yoksa en yakın üst kategori, sonra genel yüzde geçerlidir; %0 istisna "iskonto yok" demektir. Yalnız liste fiyatı olan karta gelir.
_Avoid_: kampanya, fiyat listesi

**İskonto Kaynağı** (Discount source, `DiscountSource`):
**Teklif Satırı**'ndaki yüzdenin nereden geldiği: Genel iskonto, Marka, Kategori ya da Elle. Elle yazılana program dokunmaz. Müşteriye gösterilmez.

**Alternatif Kalem** (Alternative line, `QuoteLine.MainLineId`):
Bir **Teklif Satırı**'nın yerine sunulan satır; miktarı ve birimi ana satırınkidir, toplama girmez. **Eşdeğer** olması gerekmez.
_Avoid_: muadil

**Revizyon** (Revision, `QuoteRevision`):
**Teklif**'in numaralı hali (R1, R2…). Gönderilince kilitlenir; değişiklik yeni revizyondur ve eskisi okunur kalır.
_Avoid_: versiyon

**Siparişe çevirme** (QuoteOrder):
**Teklif**'in geçerli **Revizyon**'undan seçilen satırların tek **Sipariş** olması. Arada kesilirse "Yarım kalan sipariş" (pending) olarak bekler ve "Tamamla" ile bitirilir; aldığı miktar o sırada da alınmış sayılır.

**Açık miktar** (Open quantity, `QuoteOpenQuantities`):
Bir **Teklif Satırı**'nın, kendisinden ve alternatiflerinden henüz siparişe çevrilmemiş miktarı. İptal edilen sipariş onu yeniden açmaz.

**Teklif kapatma** (Closing, `QuoteCloseKind`):
**Teklif**'i "Kaybedildi" ya da "Kapatıldı" diye sona erdirmek; "Yeniden aç" geri alır.

**Teklif Kaybı nedeni** (Loss reason, `QuoteLossReason`):
"Kaybedildi" diye kapatılan **Teklif**'in isteğe bağlı nedeni: Fiyat, Teslim süresi, Stok yok, Diğer.

**Bilgi kuru** (Information rate, `InfoRateUsd`, `InfoRateEur`):
**Teklif**'e isteğe bağlı yazılan USD ve EUR kuru; yalnız TL karşılığını gösterir. PDF'e ve **Sipariş**'e geçmez, bağlayıcı değildir.

**Teklif Ayarları** (Quote settings, `QuoteSettings`, `/teklif-ayarlari`):
**Teklif**'in varsayılan geçerlilik günü, KDV oranı, ödeme ve teslim koşulları, PDF'ine basılan genel koşullar ve banka bilgisi. Firma adı, adresi ve logosu burada değil, Firma Bilgileri'ndedir.

## Raporlar

**Min Altı / Maks Üstü** (Below min / above max, `MinMaxList`):
Kartta lokasyon için yazılmış min'in altında ya da maks'ın üstünde kalan ürünlerin raporu (`/min-maks-raporu`, Excel'li); karşılaştırma raftaki miktarla değil **Eldeki** ile yapılır, min'e ya da maks'a eşit olan listelenmez. Pasif kart Min Altı'nda görünmez, Maks Üstü'nde "Pasif" işaretiyle görünür.

**Bulunamayanlar** (Missing report):
Her **Bulunamadı işareti**nin, **Sayım Görevi**nin durumu ve sayımın bulduğuyla listesi (`/sayim/bulunamayanlar`).

**Hareket Geçmişi** (Movement history):
**Hareket**'lerin ürün, raf, lokasyon, belge, kullanıcı, cari, tür ve tarihe göre süzülen listesi (`/hareketler`); her satır kim, ne zaman, hangi belgeyle, nereden nereye sorusunu yanıtlar. **Liste** hareket başına, **Ayrıntılı Liste** kalem başına bir satırdır; "Geri al" buradan yapılır.

**Stok Durumu** (Stock status):
**Bakiye**'lerin lokasyon, raf, parti ve **Muhafaza Durumu** kırılımıyla raporu (`/stok-durumu`). **Liste** ürün × lokasyondur ve Raflar, Gelenler, Satılabilir, Gidecekler, Ayrılanlar, Hasarlı, Yoldaki, **Tahsisli** ve **Kontrolde** kolonlarını taşır; **Ayrıntılı Liste** bakiye başınadır. Yalnız pozitif bakiye görünür; **Liste**, stoğu olmayan ama **Kontrolde** miktarı olan ürünü de gösterir.

**Raf İçeriği** (Bin contents):
Bir **Lokasyon**'un **Raf**larının ve her rafta ne olduğunun raporu (`/raf-icerigi`); raf, raf harfi ya da **Alan** türüyle daraltılır.

**Rapor Görünümü** (Reporting view):
Raporların okuduğu, `reporting` şemasındaki salt okunur veritabanı view'i (`Movements`, `MovementLines`, `Documents`, `StockBalances`, `PendingReceipts`, `CategoryTree`, `Allocations`, `SaleLines`, `Reservations`, `Conditions`, `Cards`, `Categories`); diğer modüllerin tablolarını yalnız okur (ADR 0013).

## Veri aktarımı

**İçe Aktarım Şablonu** (Import template):
Bir listeyi Excel'den yüklemek için indirilen `.xlsx` dosyası: ilk sayfada Türkçe sütun başlıkları, ikinci sayfada açıklama ve örnek. Sütunlar başlık adıyla eşlenir, sıra serbesttir. Şablon kayıt silmez; güncellemede boş hücre eski değere dokunmaz (ADR 0011).

**Deneme Modu** (Dry run):
İçe aktarımın ilk aşaması: dosya okunur, her satır doğrulanır ve satır bazında Yeni / Güncellenecek / Aynı / Hatalı raporu çıkar; veritabanına hiçbir şey yazılmaz. "Onayla ve yaz" yalnız hatasız bir denemeden sonra ve aynı dosyayla çalışır (ADR 0011).
_Avoid_: önizleme, simülasyon

**Doğal Anahtar** (Natural key):
İçe aktarımda bir satırın hangi kayda karşılık geldiğini söyleyen, kullanıcının yazdığı alanlar. **Stok Kartı** için `(Marka, Tam kod)`; **İç Kod** yalnız güncellemede ikinci anahtardır. **Raf** için `(Lokasyon kodu, Raf kodu)`, **Cari** için kod, **Ana Kod** için `(Kategori, ana kod)`. Aynı doğal anahtar dosyada iki kez geçerse ikinci satır hatalıdır. **Açılış stoğu** şablonunda doğal anahtar yoktur: aynı kart, raf, muhafaza ve giriş tarihi satırları tek bakiyede birleşir (ADR 0012).

**Açılış Aktarımı** (Opening import):
`acilis-stogu` şablonunun bir çalıştırması: mevcut stok Excel'inden kart, eksik marka, raf ve stoğu açar. Belge türü `OpeningImport`, belge kimliği aktarımın `ImportId`'sidir. Dosya bir lokasyonun en çok 500 satırlık parçalarıyla yazılır; açılış bir kart ve raf için bir kez yazılır, yanlışı sayım ya da Düzeltme girişi düzeltir (ADR 0012).

**Açılış Tarihi** (Opening date):
Açılış stoğu dosyasında **Giriş Tarihi** hücresi boş satırlara yazılan giriş tarihi. Excel ekranında seçilir, varsayılanı bugündür (İstanbul), gelecekte olamaz. Yarıda kalan bir aktarım aynı dosyayla tamamlanırken yazılmış parçaların açılış tarihi geçer (ADR 0012).

## Ekranlar

**Masaüstü uygulaması** (Desktop app, `Otomasyon.Desktop`):
Web ile aynı ekranları uygulama içi sekmelerde gösteren ve pencere sormadan yazdıran Windows programı. Cihaz türü **Kanal**'da "Masaüstü uygulaması"dır; bilgisayar bir kez yönetici onayından geçer (ADR 0034).
_Avoid_: masaüstü istemcisi

**Çalışma alanı** (Workspace):
**Masaüstü uygulaması**'nda giriş yapmış bir kişinin oturumu, canlı bağlantısı ve açık **Sekme**'leri. "Kullanıcı değiştir" öbür kişinin alanını gizli ve kilitli bırakır; en çok 3 tanedir.
_Avoid_: profil

**Sekme** (Tab):
**Masaüstü uygulaması**'nda açık tek bir ekran. Ana Sayfa hep açıktır; **Çalışma alanı** başına en çok 12 sekme olur.
_Avoid_: pencere

**Kutucuk** (Tile):
Ana sayfada bir ekrana (ya da rapora) giden, simge ve adı olan bağlantı; ekran kataloğundan üretilir, yetkisi olmayan kullanıcıda görünmez ve yıldızıyla **Favori Ekran** ya da **Favori Rapor**'a eklenir. Kutucuklar Stok, Depo işlemleri, Müşteri, Eşdeğerlik, Tanımlar ve Sistem gruplarında durur; soldaki menü aynı katalogdan üretilir.
_Avoid_: kısayol, widget

**Favori Ekran / Favori Rapor** (Favorite):
Kullanıcının kutucuktaki yıldızla ana sayfaya sabitlediği ekran ya da rapor; sunucuda kullanıcıya bağlıdır (cihazlar arası aynı), tür başına en çok 24. Kullanıcının artık göremediği (izni alınmış) favori gizlenir ama silinmez ve sınıra sayılır.
_Avoid_: yer imi, sık kullanılan

**Bekleyen İşler** (Pending work):
Kullanıcıyı bekleyen işlerin sayılı listesi (süresi dolan ayırma, teslim tarihi geçen sipariş, bekleyen ürünü gelen sipariş, toplanacak sipariş, teslim bekleyen mal, toplanacak, araç bekleyen ve gelecek **Transfer**, transfer farkı, açık ve onay bekleyen sayım, sayımı başlamamış **Sayım Görevi**, kontrol bekleyen mal kabul, açık uyuşmazlık, raflanacak mal, rafa geri alınacak mal, onay bekleyen cihaz, hata alan **Zamanlanmış İş**, tanımsız ek): ana sayfa paneli, bildirim zili ve Görevler sayfası aynı sayaçları gösterir. Yalnız kullanıcının izni olan kaynaklar sayılır, sıfır satır gösterilmez ve her sayım toplamda bir kez sayılır. Zilin üstündeki sayı bu toplamdır ve bir belgeyi bir iş için bir kez sayar (aynı siparişte toplanacak, teslim bekleyen ve gecikme bir iştir; satırlar kendi sayılarını korur). Okunmamış **Bildirim** sayıya eklenmez, nokta olarak görünür. Sayaçlar **Canlı Güncelleme** ile kendiliğinden yenilenir.
_Avoid_: görev listesi, bildirim

**Bildirim** (Notification):
Eylem isteyen bir olayın saklanan haberi: acil sipariş (ya da acil depo isteği), gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım, beklenen mal geldi. Zil panelinde ve `/bildirimler`'de son 30 gün görünür. Olayın lokasyonunda o işi görme izni olana gider (olayı yapana gitmez; gelen mal bildirimi ona da gider); okundu bilgisi kişiye bağlıdır. İş bitince listede "Tamamlandı" gibi bir sözcükle durur ve okunmamış sayılmaz (ADR 0026). **Bekleyen İşler** sayacından ayrıdır.
_Avoid_: uyarı, mesaj, push

**Zamanlanmış İş** (Scheduled job, `IScheduledJob`, `JobSchedule`):
Sunucunun belirlenen sıklık ve İstanbul saatinde kendiliğinden yaptığı, uygulamayla gelen iş (bugün: eski dağıtım listelerini ve eski bildirimleri silme). Yönetici açar, kapatır, süresini ve saatini belirler, "Şimdi çalıştır" der (`/zamanlanmis-isler`). Varsayılan olarak kapalıdır; hiçbiri stok, satış, mal kabul ya da sayım kaydı silmez (ADR 0027). Yedek bunlardan biri değildir.
_Avoid_: job (arayüzde), görev (**Sayım Görevi** başkadır), otomasyon

**Çalışma Geçmişi** (Run history, `JobRun`):
Bir **Zamanlanmış İş**'in her çalışmasının kaydı: planlı mı elle mi, kim, ne zaman, ne kadar sürdü, kaç kayıt sildi, sonucu (çalışıyor, başarılı, hata, yarıda kaldı). Silinmez.
_Avoid_: log, günlük

**Canlı Güncelleme** (Live update):
Sunucunun bağlı cihazlara "bir şey değişti" dediği ince **Sinyal**; veri taşımaz, açık ekran yetkili ve lokasyon denetimli uçtan değişen kısmı yeniden okur. Yalnız ilgili izni ve lokasyonu olan kullanıcıya gider; izin alınınca, cihaz iptal edilince ya da kullanıcı pasife alınınca bağlantı kesilir. Bağlantı kopunca üst çubukta soluk bir simge çıkar, dönünce her ekran bir kez tazelenir. Formlar canlı yenilenmez (girdi bozulmasın); liste ikinci sayfaya inildiyse "Liste değişti · Yenile" şeridi çıkar.
_Avoid_: bildirim, push, anlık veri

**Sinyal / Konu** (Live signal, topic):
**Canlı Güncelleme**'nin tek mesajı ve türü: `Stock = 1`, `Reservations = 2`, `Counts = 3`, `Devices = 4`, `Catalog = 5`, `Receiving = 7`, `Putaway = 8`, `Picking = 9`, `Transfers = 10`, `Notifications = 11`, `Jobs = 12`, `Quotes = 13`, `PartyCrm = 14` (**İlgili Kişi** ve **Aktivite**) (`Access = 6` yalnız sunucu içidir). Sinyal ürün, raf ve lokasyon kimliklerini (en çok 50; fazlası "geniş": o konudaki her şeyi yeniden oku) taşır, miktar ya da ad taşımaz. `Reservations` müşteri siparişlerinin konusudur. Konu numaraları değişmez; yeni konu yeni numara alır.
_Avoid_: olay, event (stok yazıldı olayı Inventory içidir)

**Tara** (Scan):
Kamerayla (ya da elle yazarak) yalnız raf etiketini, ürün barkodunu veya iç kodu okuyan tek düğme: raf etiketi **Raf Sorgula**'yı, ürün kodu **Ürün Ara** ayrıntısını açar. Belge ya da cari kodu okumaz.
_Avoid_: tarama ekranı, barkod okuyucu

## Yetki

**Rol** (Role):
Bir işi yapan kullanıcılara birlikte verilen **İzin**lerin adı (ör. Depo Personeli).

**İzin** (Permission):
Bir modüldeki bir özelliğin bir işlemini yapma yetkisi; **Kanal** bazında verilir. Toplama ve teslim izinleri: `Inventory.PickList.View` (görüntüle), `.Execute` (topla), `.Export`; `Inventory.DeliveryNotes.View`, `.Export`; `Inventory.Price.Change` (yazılmış satış fiyatını değiştir).

**Kişisel İzin** (User permission):
**Rol**den bağımsız olarak bir kullanıcıya verilen (Ver) ya da ondan alınan (Engelle) **İzin**; Engelle her zaman kazanır.

**Kanal** (Channel):
Kullanıcının sisteme bağlandığı cihaz türü: Telefon, Bilgisayar veya Masaüstü uygulaması. Telefon düzeni kanal değil ekran genişliğidir: 375 px'lik bir masaüstü tarayıcı Bilgisayar izinleriyle çalışır; kanalı yalnız sunucu, kayıtlı cihazdan belirler.

**Kayıtlı Cihaz** (Registered device):
Yönetici onayıyla tanınan ve türü belirlenen cihaz; **Kanal** buradan belirlenir.

## Raporlar

Satış raporlarında satış, **Satış** çıkışı ile **Teslim**'dir; geri alınan satış hiçbir dönemde yoktur. Tutar para birimi başınadır ve yalnız satış fiyatını gören kullanıcıya gösterilir (ADR 0024).

**Müşteri × Ürün Satışı**:
Bir dönemde hangi müşterinin hangi **Stok Kartı**'ndan ne kadar aldığı; müşteriye göre sıralanır.

**Ürün × Müşteri Satışı**:
Aynı satırların **Stok Kartı**'na göre sıralanmışı: bir kartı kimler aldı.

**Eşdeğer Grup Satışı**:
Birbirinin **Eşdeğer**i olan kartların satışı tek satırda. Her kart bir kez sayılır: önce elle kurulan **Eşdeğer Grubu**, yoksa kök kategorisindeki **Eşdeğerlik Anahtarı**, yoksa kartın kendisi. Geçişlilik yoktur, **Koşullu Eşdeğer**ler ve kart istisnaları katılmaz. Farklı temel birimli kartlar ayrı satırdır.

**Hareketsiz Stok**:
Raflarda ya da **Gelenler**'de malı olan, en eski malı seçilen süreden (başlangıçta 180 gün) önce girmiş ve o sürede satılmamış, teslim edilmemiş, iç kullanılmamış **Stok Kartı**'ları. Transfer, taşıma, sayım ve fire kullanım sayılmaz.

**Açık / Eski Muhafazalı**:
Raflarda ve **Gelenler**'de **Muhafaza Durumu** varsayılan ya da "Belirtilmemiş" olmayan bakiyeler, en eski **Giriş Tarihi** önce. Gün sayısı giriş tarihinden sayılır; paketin ne zaman açıldığı tutulmaz.

**Süresi Dolan Ayırmalar**:
Son günü geçmiş **Ayırma**'ların **Ayrılanlar** ve **Gidecekler**'de hâlâ tuttuğu mal, belge ve kart başına bir satır. Son günün kendisinde süre dolmamıştır.

**Alım Önerisi** (Purchase suggestion, `PurchaseSuggestionList`):
Tedarikçiden ne kadar alınacağının raporu (`/alim-onerisi`, Excel'li); **Eşdeğer** küme ve temel birim başına bir satır, altında kartlar. Öneri = aylık ortalama satış (90 gün) × **Hedef ay** + **Bekleyen** − eldeki. Buradaki eldeki bütün lokasyonların toplamıdır: Raf + Gelenler − tahsis + müşteriye bağlı olmayan transfer malı + **Rafa geri alınacak** + **Kontrolde**; **Hasarlı** sayılmaz. **İkmal Önerisi**'nin **Eldeki**'sinden farklıdır. Stok yazmaz, saklanmaz (ADR 0025).
_Avoid_: sipariş önerisi (**Sipariş** müşterinindir)

**Satış hızı** (Sales speed, `Monthly30`, `Monthly90`, `Monthly365`):
Son 30, 90 ve 365 günün aylık (30 gün) ortalama satışı. Satış geçmişi dönemden kısaysa geçmişin gününe, ama en az 30 güne bölünür.

**Hedef ay** (Target months, `TargetMonths`):
Bir kategoride kaç aylık satışın stokta tutulacağı: tam sayı, 0-120. Boşsa üst kategoriden, hiçbirinde yoksa 3; 0 stok tutulmaz.
