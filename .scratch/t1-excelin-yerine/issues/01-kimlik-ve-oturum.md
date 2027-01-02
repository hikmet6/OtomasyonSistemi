# 01 – Kimlik ve oturum

Status: resolved

## Kapsam

- ASP.NET Core Identity; `identity` şeması ve kendi DbContext'i. Kullanıcı kartı: ad soyad, kullanıcı adı, e-posta, telefon, aktif/pasif.
- Web istemcisiyle aynı origin'de cookie oturumu: giriş, çıkış, oturum süresi. Paylaşılan cihazlar olduğu için "beni hatırla" yok.
- Şifre kuralı, hatalı denemede kilitleme; şifreyi yönetici sıfırlar.
- Kurulumda ilk yönetici hesabının oluşturulması.
- Tüm tablolardaki Created/Updated By/At alanlarını dolduran ortak altyapı (Infrastructure) bu işte kurulur.

## Kabul ölçütleri

- Oturumu olmayan istek `/api/*` uçlarında 401 alır; istemci giriş sayfasına yönlenir.
- Art arda 5 hatalı denemeden sonra hesap kilitlenir (süre ayarlanabilir). **Not (2027-01-02):** artık hesap kilitlenmez; aşağıdaki nota bakın.
- Şifreler hash'li saklanır; hiçbir uç şifre ya da hash döndürmez.
- Entegrasyon testleri LocalDB'ye karşı çalışır.

## Bağlam

ADR 0004 · GLOSSARY: Rol

## Comments

**2026-12-01 — uygulandı.** API (`/api/auth/*`, `/api/users/*`) LocalDB'ye karşı 22 entegrasyon testiyle; giriş ekranı tarayıcıda elle doğrulandı (girişe yönlendirme, hatalı şifre mesajı, giriş, çıkış). Bilinçli seçimler:
- Kullanıcı yönetimi 02'ye kadar geçici "Yönetici" rolüyle korunuyor.
- İlk yönetici `Bootstrap:Admin` ayarlarından, veritabanında hiç kullanıcı yokken oluşturuluyor; üretimde şifre ortam değişkeniyle verilmeli.
- 5. hatalı deneme hesabı kilitler ve hemen 423 döner; kilit süresi `Identity:LockoutMinutes` (15), oturum süresi `Identity:SessionHours` (10, kullanıldıkça uzar).
- Oturum her istekte güvenlik damgasıyla doğrulanıyor; pasife alma ve şifre sıfırlama açık oturumları hemen düşürüyor.
- Oturumsuz kullanıcıların yaptığı değişiklikler (ör. hatalı giriş sayacı) kim/ne zaman alanlarını değiştirmiyor.
- Kilit yanıtı (423) kullanıcı adının var olduğunu belli ediyor; 6 kişilik iç sistem için kabul edildi.
Devredilenler: API çağrısında gelen 401 ile girişe yönlendirme → 16; katalog izinleri ve rol değişikliklerinin kaydı → 02; ters vekil başlıkları → 18.

**2027-01-02 — yanlış şifre.** Identity'nin hesap kilidi kullanılmaz. Onaylı cihazdan gelen yanlış şifreler kullanıcı ve cihaz başına sayılır: 5'incisi 423 döner ve kullanıcı yalnız o cihazda 15 dakika reddedilir. Öteki sınırlar ADR 0004'tedir (`.scratch/masaustu/issues/11-kopya-cihaz-anahtariyla-kilitleme.md`).
