# Yetki: kodda tanımlı izin kataloğu, kanal bazında izin, kanal kayıtlı cihazdan

Kullanıcının istediği yetki, modülün ötesinde özelliğe ve cihaza iniyor: bir depo personeli telefonda yalnızca toplama listesini, bilgisayarda ürün aramayı da kullanabilmeli; bazı kullanıcılar yalnızca işyerindeki bilgisayardan girebilmeli; roller dışında kişiye özel izin verilebilmeli. Buna göre:

- Kimlik ASP.NET Core Identity ile tutulur (hash'li şifre; yanlış şifreleri Identity'nin hesap kilidi değil, bizim sayımımız sınırlar, aşağıda); web istemcisi API ile aynı origin'den sunulduğu için oturum cookie ile taşınır, masaüstü uygulaması geldiğinde token eklenir.
- İzinler `Modül.Özellik.İşlem` anahtarlarıdır ve kodda tanımlanıp açılışta veritabanına senkronlanır; kodun denetlemediği bir izin ekrandan oluşturulamaz.
- Her izin bir kanal için verilir: Telefon, Bilgisayar veya Masaüstü uygulaması. Kanal, yöneticinin bir kez onaylayıp türünü seçtiği kayıtlı cihazdan okunur; tarayıcının bildirdiği cihaz türüne güvenilmez, çünkü iPhone'da "Masaüstü Web Sitesini İste" ile telefon kendini Mac olarak tanıtır. **Not (2027-01-01, ADR 0034):** masaüstü kapısından kaydolan cihaz baştan "Masaüstü uygulaması" türündedir; onay bu türü tarayıcıya veremez, uygulamadan alamaz. Token ile giriş ADR 0034'te karara bağlandı.
- Etkin izin = rollerden gelenler + kişiye özel "Ver" − kişiye özel "Engelle"; Engelle her zaman kazanır. Lokasyon erişimi (Görüntüle / İşlem) ayrıca kontrol edilir.

## Considered Options

- **Kullanıcının ER'ındaki Policy katmanı (Rol → Policy → İzin):** 6 kullanıcı için ek bir dolaylılık; ekrandaki modül/özellik ağacı aynı gruplamayı sağlıyor, reddedildi.
- **Yalnızca uygulama türü (Web / Masaüstü) kanalı:** Masaüstü uygulaması gelene kadar telefon ve bilgisayardaki web izinleri ayrılamaz, kullanıcının örneğini karşılamaz; reddedildi.
- **"Sadece işyerinden giriş" için yalnızca IP listesi:** Mobil veri ya da VPN ile kolay aşılır; IP listesi ek katman olarak kalır, asıl kontrol kayıtlı cihazdır.

## Consequences

- Her yeni cihaz (telefon, mağaza bilgisayarı, ileride masaüstü uygulaması) ilk girişte yönetici onayı bekler; iPhone'da ana ekrana eklenen uygulama Safari'den ayrı bir cihaz sayılır.
- **Yanlış şifreler kişi ve cihaz başına sayılır (2027-01-02).** Kullanıcıya açık onaylı bir cihazdan gelen yanlış şifre o kullanıcıyı yalnız o cihazda reddettirir; kopyalanmış bir cihaz anahtarı, meslektaşı kendi cihazlarının dışında bırakamasın diye. Öbür denemeler (onaysız cihaz, bilinmeyen ya da pasif ad) yabancı sayılır; yabancı onaylı cihazlara dokunamaz. Identity'nin hesap kilidi artık kullanılmaz.

| Bir kullanıcı adı için | Sınır (15 dakika) |
|---|---|
| bir onaylı cihaz | 5 |
| bütün onaylı cihazlar birlikte | 20 |
| yabancılar, ad ve ağ başına | 5 |
| yabancılar, ad başına | 35 |
| hepsi birlikte | 55 |

  Cihazın süresi son denemeden, yabancıların süresi ilk denemeden başlar; bu yüzden yabancıların iki süresinin sınırında daha çok deneme yan yana gelebilir. Cihaz sayımları veritabanındadır ve yeniden başlatmada kalır; yabancı sayımları bellektedir ve unutulur.
- **Kopyalanmış anahtarla yapılabilenler.** Bir anahtar: kullanıcı başına 15 dakikada 5 tahmin (yabancılarla 40); deneme sürdükçe o kullanıcı o cihazda reddedilir, cihaz iptal edilene kadar. İki anahtar: 10 (45); o iki cihaz reddeder, öbürleri çalışır. Dört anahtar: 20'ye varılır (55) ve bütün onaylı cihazları reddeder.
