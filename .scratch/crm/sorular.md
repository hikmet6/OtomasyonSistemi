# CRM – Sahip soruları

Durum: bütün sorular cevaplandı (2027-01-01)

Sahip (2027-01-01): "CRM modülü ve masaüstü uygulaması dışındaki yapılacak modülleri şimdilik iptal ediyoruz."

Bunun için kur, siparişe ya da teslim edilmiş satışa sonradan elle yazılır; fatura başka bir programda kesilir.

Aşağıdaki sorular ve cevaplar iş tanımından kaydedildi; sahibin asıl Türkçe cevapları elde değildir.

### S38. Kaydı olmayan firmaya teklif

**Karar:** CRM modüllerinde normalde nasıl yapılıyorsa öyle (aday müşteri olarak).

**Uygulaması:** Cari kartı "Aday müşteri" durumuyla açılır; aday müşteri sayılmaz, satış ve sipariş ekranlarında seçilemez. İlk siparişle ya da "Müşteriye çevir" ile müşteri olur.

### S39. Kartsız satır

**Karar:** evet: satır kartsız serbest metin olabilir, siparişe giderken karta bağlanır.

**Uygulaması:** Satırda açıklama zorunlu, stok kartı isteğe bağlıdır. "Siparişe çevir" penceresinde serbest satır, birimi satırla aynı olan bir karta bağlanmadan sipariş olmaz.

### S40. Teklifin para birimi

**Karar:** para birimi satır başına farklı olabilir (sahip tek para birimini reddetti).

**Uygulaması:** Her satır TRY, USD ya da EUR taşır. Toplamlar para birimi başına ayrıdır; para birimleri birbirine eklenmez.

### S41. Teklifin kuru

**Karar:** kur siparişin değil faturanın kesildiği günün kurudur, şimdilik elle yazılır.

**Uygulaması:** Teklif ve sipariş bağlayıcı kur taşımaz; tekliften doğan siparişin kuru boştur. Teslimden sonra "Kur gir" ile fişin dövizli satırlarına kur yazılır.

### S42. KDV

**Karar:** evet: fiyatlar KDV hariç, KDV ve genel toplam altta ayrı.

**Uygulaması:** Varsayılan oran ayardadır (%20), satırda değiştirilir. KDV oran başına hesaplanır ve matrahın altında ayrı gösterilir.

### S43. İskonto

**Karar:** evet: liste fiyatı, iskonto yüzdesi ve net fiyat ayrı tutulur, PDF'te iskontonun görünmesi teklif başına seçilir.

**Uygulaması:** Yüzde yazılınca net, net yazılınca yüzde hesaplanır. "PDF'te iskonto gösterilsin" kapalıysa PDF'te yalnız net fiyat vardır ve iskontoyu belli eden hiçbir şey yoktur.

### S44. Gönderilmiş teklifin değişmesi

**Karar:** evet: gönderilen teklif kilitlenir, değişiklik yeni revizyon açar, eskisi okunur kalır.

**Uygulaması:** "Gönderildi olarak işaretle" revizyonu kalıcı kilitler ve PDF'ini saklar. "Revize et" açık miktarlarla yeni taslak revizyon açar.

### S45. Bir kısmın siparişe dönmesi

**Karar:** evet: seçilen satır ve miktarlar sipariş olur, kalan geçerlilik bitene ya da elle kapatılana kadar açık kalır.

**Uygulaması:** Her kalemde açık miktar, teklif miktarından sipariş olanlar düşülerek bulunur. Geçerliliği bitmiş teklif uyarıyla yine siparişe çevrilebilir.

### S46. Teklif stok ayırır mı?

**Karar:** teklif stok ayırmaz, yalnız sipariş ayırır.

**Uygulaması:** Teklif hiçbir stok kaydı yazmaz. Siparişe çevrilince sipariş eldeki serbest maldan hemen tahsis eder, eksik "bekleyen" kalır.

### S47. Kaybedilen teklif

**Karar:** kaybedilen teklife isteğe bağlı neden (fiyat, teslim süresi, stok yok, diğer).

**Uygulaması:** "Kaybedildi" ile kapatırken neden ve not seçilebilir; boş bırakılabilir. Kapatılan teklif yeniden açılabilir.

### S72. Müşteriye özel iskontonun kuralı

**Karar:** "S72- Önerdiğin gibi evet." Öneri: müşteri başına bir genel yüzde, isteğe bağlı marka ya da kategori istisnaları; en özeli geçerlidir (ör. genel %10, SKF %5).

**Uygulaması:** Sıra marka istisnası, kategori istisnası (en yakın üst kategori dahil), genel yüzdedir. Yüzde teklif satırında kaynağıyla görünür ve değiştirilebilir.

## Sorulmadan verilenler

Sahip isterse sonradan değiştirilebilir.

### İlgili kişi ve aktivite

- İlgili kişinin yalnız adı zorunludur; kişi silinmez, pasife alınır, alanları boşaltılabilir.
- Telefon, e-posta ve not ayrı izinle görülür.
- Aktivite türleri: Telefon, Ziyaret, E-posta, Not. İleri tarihli aktivite yazılamaz, hatırlatma yoktur.
- Aktivite metni en çok 4000 karakterdir.
- Aktiviteleri yazma izni olan herkes, başkasının kaydını da düzeltir ve siler; silinenin metni boşaltılır (KVKK), "düzenlendi" bilgisi görünür.
- Başlangıç izinleri: Satış Personeli ve Şube Sorumlusu; teklif Excel'i, Teklif Ayarları ve Müşteri İskontoları yalnız Şube Sorumlusu. Firma Bilgileri ve Genel Kur yalnız Yönetici. Yönetici hepsine sahiptir.

### Aday

- Aday aynı zamanda tedarikçi olabilir. Perakende aday olamaz.
- Müşteri olmuş cari, müşteriliği kaldırılsa da yeniden aday yapılamaz.
- Excel'e "Aday" sütunu gelir; sütunsuz eski dosya yine yüklenir.

### Teklif

- Teklif numarası `TK-000001`; teklif silinmez.
- Müşteri yalnız hiç revizyon gönderilmemişken değiştirilebilir.
- Geçerlilik varsayılanı 15 gündür ve son gün dahildir.
- Bir revizyonda alternatiflerle birlikte en çok 200 satır.
- Alternatif, ana satırın miktarını ve birimini taşır; toplama girmez; alternatifin alternatifi olmaz.
- Pasif kart uyarıyla teklife girer. Seri takipli kart teklife girer, siparişte reddedilir.
- Net fiyat liste fiyatından yüksek olamaz; liste fiyatı yoksa iskonto da yoktur.
- Tutarlar satırda 2 haneye yarımdan yukarı yuvarlanır.
- USD ve EUR için bilgi kuru yazılabilir; TL karşılığı yalnız bilgidir, PDF'e basılmaz.
- Program e-posta göndermez; PDF indirilip elle gönderilir.
- Yeni revizyon yalnız açık miktarları kopyalar.
- Sipariş sonradan iptal edilse de teklifteki miktar yeniden açılmaz.

### PDF ve ayarlar

- PDF'te müşterinin unvanı, adresi (S75) ve ilgili kişinin adı vardır; telefonu, e-postası ve vergi numarası yoktur. PDF'i yalnız cari detaylarını görme izni olan açar.
- Taslak PDF'in her sayfasında "TASLAK" yazar.
- Logo PNG ya da JPEG, en çok 1 MB ve kenar başına 3000 piksel.
- Firma adı boş bırakılamaz (Firma Bilgileri).
- Başlangıç genel koşulu: "Fiyatlarımıza KDV dahil değildir. Dövizli tutarlar fatura günündeki kurla hesaplanır."

### Siparişe çevirme ve kur

- Siparişe net fiyat gider; sipariş notu "Teklif TK-000001 / R2" diye başlar.
- Aynı kart iki satırda aynı birim, döviz ve fiyatla seçilirse tek satır olur; farklıysa ayrı siparişler gerekir.
- "Kur gir" fişte döviz başına tek kur ister; istenirse yazılmış kurları da değiştirir. Fiyat ve tutar değişmez.

## Sonradan sorulan ve cevaplananlar (sahip, 2027-01-01)

- "Kur için yönetici kullanıcı genel kur'u girsin . Önerilen kur olarak o baz alınsın. Sipariş ve teslimde o kur önerilsin istenirse elle değiştirilebilsin." → issue 10. Öneri bağlayıcı değildir; S41 geçerlidir.
- "Teklif fiyatı: müşteriye özel iskonto otomatik gelmesi eklensin." → issue 11.
- S75, "Teklif PDF'inde müşterinin adresi yazsın mı?": "Evet" → issue 06 ve 13.
- S76, "Firma adınız belgelerde nasıl yazılsın?": "Ben ayarlardan ekleyebileyim sonrasında her yerde aynı gözüksün.Ben değiştirebileyim." → issue 13.
- S78, logo: "Geçici simge ile başlayalım daha sonra değiştirebileyim." → issue 13.
