# 11 – Kopya cihaz anahtarıyla başkasının hesabı kilitlenebilir

Status: resolved

02 numaralı iş incelenirken bulundu (DEV-2). Web'de önceden de vardı (kopyalanmış cihaz çereziyle); uygulamanın kapısı aynı şeye ikinci bir yol.

- **Kullanıcı ne görür:** Doğru şifresini kendi onaylı cihazında yazdığı halde "Çok fazla hatalı deneme yapıldı" cevabını alır (423, 15 dakika). Denemeler yinelendikçe giremez. Yönetici de aynı yolla kilitlenebilir. Açık oturumlar sürer.
- **Ne zaman:** Herkese açık onaylı bir cihazın token'ı ya da cihaz çerezi kopyalanmışsa. Elinde kopyası olan biri, kendi hesabı pasife alınmış olsa da, internetten başkasının adıyla 5 yanlış şifre gönderir; bunlar o kişinin kendi cihazından gelmiş sayılır. "Yalnızca işyeri ağından" işareti engellemez, çünkü ağa şifreden sonra bakılır. Yönetici o cihazı iptal edene kadar sürer.
- **Nasıl ölçüldü:** Geçici testlerle; cihazı elinde tutan kullanıcı pasifken dışarıdaki bir adresten 5 yanlış şifre: 401, 401, 401, 401, 423. Ardından meslektaşın kendi onaylı uygulamasında doğru şifresi 423. Web kapısında kopya çerezle ve bu işten önceki kodda (2c493ef) aynı sonuç. Token ya da çerez olmadan 7 deneme kimseyi kilitlemedi. Kilit süresi dolup cihaz iptal edildikten sonra aynı denemeler yöneticiye dokunmadı.
- **Yeri:** `src/Modules/Identity/Otomasyon.Modules.Identity/SignInFlow.cs`, `RunAsync`: kullanıcıya açık onaylı cihazdan gelen yanlış şifre hesabı kilitler (ADR 0004).
- **Ucuz adım:** "çok deneme, bir süre kapalı" günlük satırına onaylı cihazın adını yazmak. Bugün satırda yalnız sebep, kullanıcı adı ve adres var; yönetici hangi cihazı iptal edeceğini göremez. İptal edilen kayıt yeniden onaylanmamalı, yoksa kopya yine geçer.
- **Büyük adım:** Yanlış şifreleri kullanıcı ve cihaz başına sayıp yalnız o cihazı reddetmek (iki kapıda). ADR 0004'ün bir kuralını değiştirir.

## Bilinmeyenler

- Canlıda yaşanıp yaşanmadığı.
- Bir token'ın ya da çerezin bir bilgisayardan pratikte ne kadar kolay kopyalanacağı denenmedi.

Ne zaman yapılacağına karar verilmedi.

## Comments

**2027-01-02 — düzeltildi (iki adım da).** Reddedilen giriş satırı onaylı cihazın adını ve numarasını yazar. Yanlış şifreler kullanıcı ve cihaz başına sayılır; Identity'nin hesap kilidi kullanılmaz (ADR 0004). Yeni tablo: `identity.WrongPasswordCounts`.

- **Sınırlar (bir ad, 15 dakika):** bir onaylı cihaz 5; bütün onaylı cihazlar 20; yabancılar ad ve ağ başına 5, ad başına 35; hepsi birlikte 55.
- **Yanında:** ad nasıl yazılırsa yazılsın yabancılar için tek sayım; yazılan ad günlük satırındaki adresi ya da cihazı taklit edemez (aşağıda kalan benzer işaretler dışında); `status` reddeden cihazları yazar; `activate` ve yeni şifre hemen açar.
- **Commit'ler:** bb803fc9, ac3789d3, 1d6e050d, 4670f187, a298e9fe, 52e575c1, 86c8eb90, 542a6a5d, 241111d1, 70d85be5.
- **Açık kalanlar:** deneme sürdükçe anahtarı kopyalanan cihaz, o cihaz iptal edilene kadar kendi kullanıcılarını reddeder; dört kopya anahtarla bütün onaylı cihazlar yine reddeder. Bulunan küçük kusurlar ve test boşlukları 13 numaralı kayıttadır. Penceresiz tarayıcıda, geçici veritabanıyla denendi: kopyadan beş yanlış şifreden sonra kişi öbür cihazından girdi, kopya reddedildi, `status` cihazı yazdı, `activate` açtı. Gerçek telefonda ve https ile denenmedi. Yukarıdaki "Bilinmeyenler" duruyor.
