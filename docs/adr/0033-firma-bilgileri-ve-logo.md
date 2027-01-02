# Firma adı ve logosu uygulamadan değiştirilir

Durum: kabul edildi (2027-01-01).

Firma adı yalnız sunucu ayarındaydı ve ilk açılıştan sonra değiştirilemiyordu. Fişlerde logo yoktu; teklif belgesi adres ve vergi bilgisi de ister.

## Kural

- Firma Bilgileri ekranında ad, adres, telefon, e-posta, web adresi, vergi dairesi, vergi numarası ve logo yazılır. Ad dışında hepsi boş kalabilir.
- `Organization:CompanyName` yalnız **ilk açılışın** adıdır. Firma kaydı varken hiçbir açılış adı ayardan yazmaz.
- Yazma `Organization.Company.Manage` iznidir (başlangıçta yalnız Yönetici). Okumak için giriş yapmış olmak yeter: bilgiler firmanın kendisinindir ve kâğıtta zaten yazar.
- Ad ve bilgiler birlikte, tek sürümle kaydedilir (ADR 0028). Logo ayrı kaydedilir; yazılmakta olan bilgilere dokunmaz. Logonun sürümü özetidir: değiştiren ve kaldıran, ekranda gördüğü logonun özetini gönderir; başka bir logo duruyorsa 409 alır.

## Logo

- Yalnız PNG ve JPEG. Türü dosyanın adı ya da gönderenin dediği değil, **baytları** belirler: imza ve başlıktan okunan ölçü. En çok 1 MB, her kenarı en çok 3000 piksel. SVG alınmaz, çünkü betik taşıyabilir.
- Veritabanında, kendi satırında durur (`org.CompanyLogos`); yedeğe girer, ek dosya klasörü gerekmez.
- Tek adresten, giriş yapmış olana verilir: sabit tür, `nosniff`, betiksiz (`default-src 'none'; sandbox`). Adres içeriğin özetini taşır; tarayıcı resmi saklar, yeni logo yeni adres demektir. Oturum çerezi her istekte yenilenirken saklamayı yasakladığından bu cevabın son sözü sunucunun ilk adımındadır (`SiteHosting`); saklanan cevap oturum çerezi taşımaz. Saklanabilen tek cevap budur.

## Nerede görünür

- Üst çubukta program adının yerine (telefonda ikisi de yoktur) ve firma adını taşıyan A4 kâğıtların başında: teslim fişi, sevk fişi, dağıtım listesi. Hepsi tek bileşenle basar (`CompanyHead`). Logo yoksa görünüm eskisi gibidir. "Yazdır" logo resmi gelene kadar açılmaz; gelemezse sayfa logosuz basılacağını söyler.
- Teklif PDF'i (ADR 0031) adı ve logoyla birlikte adresi, iletişim ve vergi bilgilerini de basar; gönderilmiş revizyonun saklanan dosyası gönderildiği günkü bilgileri taşır.
- Masaüstü uygulamasının web view'unda çerez yoktur: logo adresini program, kişinin oturumuyla okuduğu baytlarla cevaplar. Aynı logo pencerenin sol şeridinde de durur.
- Her açılışta yeniden okunur; değişiklik için yeniden başlatma gerekmez. Sunucuda belge üreten modüller `ICompanyProfile` ile okur.
- Giriş sayfasında firma adı da logo da yoktur: giriş yapmamış birine firma söylenmez.

## Bilinen sınırlar

- **Telefonun ana ekran simgesi logoyu izlemez**; uygulamayla yayınlanan sabit dosyadır. Değişmesi için logo dosyası sonraki yayına verilir, sonra telefonda uygulama ana ekrandan silinip yeniden eklenir.
- Adres, telefon ve vergi bilgileri teslim fişi, sevk fişi ve dağıtım listesinde basılmaz.
- Resmin tamamı çözülmez: başlığı doğru, gerisi bozuk bir dosya kabul edilir ve ekranda kırık görünür.
- Eski bir fiş yeniden basılınca firmanın bugünkü adını ve logosunu taşır.
