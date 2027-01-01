# 02 – Sunucuda token ile giriş

Status: resolved
Blocked by: yok

## Kapsam

- ADR 0034'ün sunucu tarafı (Identity modülü).
- `POST /api/auth/desktop/login` ve `.../logout`; `identity.DesktopSessions`.
- Politika şeması: `Bearer` taşıyan istek masaüstü şemasına, öbürü çereze.
- Cihaz token'ı, `DesktopApp` türü, kanal kuralı, onay penceresinde sabit tür.
- `admin approve-device --kind app` ve `status`.
- Canlı hub'da `ILiveAccess.IdentifyAsync` cihazı iki kaynaktan da okur.

## Kabul ölçütleri

- [x] Çerez uçları ve ayarları değişmemiştir; `GET /api/auth/me` ikisine de cevap verir.
- [x] Veritabanında oturum token'ının yalnız SHA-256 özeti vardır; günlükte token yoktur.
- [x] Süre kayar (`Identity:SessionHours`); `LastUsed` ve `Expires` en çok 5 dakikada bir yazılır.
- [x] Çıkıştan ve cihaz iptalinden sonra aynı token 401 alır; şifre sıfırlama ve pasife almadan sonraki istek 401 alır.
- [x] Bir bilgisayarın süresi dolan oturum satırları sonraki girişinde silinir.
- [x] `Bearer` taşıyan istekte çerez yok sayılır; adres satırındaki token kabul edilmez.
- [x] Cihaz çerezi cihaz token'ı yerine, cihaz token'ı cihaz çerezi yerine geçmez.
- [x] Onay bekleyen cevap (403) cihaz token'ını taşır.
- [x] Masaüstü cihazı beklerken de `DesktopApp`'tir; onay bu türü ne tarayıcıya verir ne uygulamadan alır.
- [x] `DesktopApp` yalnız masaüstü şemasında, Telefon ve Bilgisayar yalnız çerezli istekte sayılır.
- [x] Yöneticinin ilk cihazı masaüstü kapısından gelirse `DesktopApp` olarak hemen onaylanır.
- [x] Hız sınırı, kilitleme, işyeri ağı, giriş izni, günlük ve Türkçe ret sözleri iki kapıda tek koddan gelir.
- [x] Yanlış `--kind` sözle reddedilir; `status` "masaüstü uygulaması" yazar.
- [x] Testler geliştirme veritabanına dokunmaz.
