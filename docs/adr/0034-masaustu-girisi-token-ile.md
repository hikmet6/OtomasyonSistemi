# Masaüstü uygulaması ayrı bir kapıdan, sunucuda sonlandırılabilen token ile giriş yapar

Durum: kabul edildi (2027-01-01).

Web çerezle girer. Bu karar ADR 0004'ün "masaüstü uygulaması geldiğinde token eklenir" cümlesini ve ADR 0014'ün masaüstü uygulaması "çerez yerine token ile gelen kimliği `ILiveAccess.IdentifyAsync`'e okutmalıdır" cümlesini yerine getirir.

## Kapı ve oturum

- `POST /api/auth/desktop/login` ve `POST /api/auth/desktop/logout`. Çerez uçları ve çerez ayarları olduğu gibi kalır. `GET /api/auth/me` ikisine de hizmet eder. Tarayıcı kapısına (`/api/auth/login`, `/logout`) `Bearer` başlığıyla gelen istek 400 alır.
- Oturum `identity.DesktopSessions` satırıdır: kimlik, 256 bit rastgele token'ın SHA-256 özeti (benzersiz), kullanıcı, cihaz, girişteki güvenlik damgası, açılış, son kullanım, bitiş. Token'ın kendisi saklanmaz ve günlüğe yazılmaz.
- Süre kayar ve çerez gibi `Identity:SessionHours` (10) saattir. `LastUsedAt` ve `ExpiresAt` en çok 5 dakikada bir yazılır.
- Çıkış satırı siler: token hemen ölür. Çıkış kapısı kimlik doğrulamaz, token ne olursa olsun 204 döner; sunucuya ulaşan çıkış, uygulama o arada gitse de yapılır. Cihaz iptali o cihazın satırlarını siler. Şifre sıfırlama ve pasife alma damgayı değiştirir: sonraki istek 401 alır. Bir bilgisayarın süresi dolan satırları o bilgisayarın sonraki girişinde silinir; bir oturum satırı hep cihazının satırı tutulurken silinir.
- Varsayılan şema bir politika şemasıdır. `Authorization: Bearer` taşıyan istek ve masaüstü kapısındaki istek yalnız masaüstü şemasına gider (çerezleri yok sayılır); öbürleri eskisi gibi çereze. Token yalnız başlıkta gider, adres satırında asla (.NET SignalR istemcisi başlık yollar).
- Hız sınırı, kilitleme ve yabancı sayımı, işyeri ağı, kanal için giriş izni, günlük satırları ve Türkçe ret sözleri iki kapıda ortaktır ve tek yerdedir.
- Canlı güncellemede `ILiveAccess.IdentifyAsync` isteğin cihazını iki kaynaktan da okur; oturumu kapanan ya da süresi dolan bağlantı kesilir.

## Cihaz ve kanal

- Cihaz token'ı uzun ömürlüdür: cihaz kimliği, Data Protection ile kendi amacıyla (`Otomasyon.Identity.DesktopDevice.v1`) korunur. Böylece cihaz çerezi cihaz token'ı, token da çerez yerine geçemez.
- Yalnız giriş gövdesinde gider; başarılı cevap ile "onay bekliyor" ve "iptal edildi" 403'leri onu taşır. Sonraki istekler cihazı oturum satırından alır.
- Masaüstü kapısından kaydolan cihaz beklerken de `Kind = DesktopApp`'tir. Onay bu türü tarayıcıya veremez, uygulamadan alamaz. Yeni sütun yoktur; onay penceresi türü sabit gösterir. Cihazlar ekranı da bir cihaza user agent'ına bakıp "Masaüstü uygulaması" demez.
- Kanal kuralı: `DesktopApp` yalnız masaüstü şemasındaki istekte, Telefon ve Bilgisayar yalnız çerezli istekte sayılır.
- Hiç onaylı cihaz yokken yöneticinin cihazı bugünkü gibi hemen onaylanır; masaüstü kapısından geldiyse `DesktopApp` olur.
- `admin approve-device`: uygulamanın cihazı `--kind app` ile onaylanır; yanlış tür sözle reddedilir. `status` onu "masaüstü uygulaması" diye yazar.

## İstemcide saklama

- Oturum token'ı yalnız programın belleğindedir: her açılışta şifre istenir.
- Cihaz token'ı DPAPI (`CurrentUser`) ile uygulamanın veri klasöründe, onu veren sunucunun adresiyle birlikte durur ve yalnız o sunucuya gönderilir.

## Considered Options

- **ASP.NET Core Identity bearer token'ları.** Reddedildi. Çıkışta geri alınamaz, yenileme token'ı ister ve güvenlik damgasını yalnız yenilemede denetler. Hızlı kullanıcı değiştirme oturumun gerçekten bitmesini ister.
- **JWT.** Aynı nedenlerle reddedildi.
- **Çerez ve `CookieContainer`.** Reddedildi. Uygulamayı tarayıcıdan ayıran bir şey olmazdı; "Masaüstü uygulaması" kanalı yalnız yöneticinin seçimine kalırdı.
- **Oturum token'ını diske yazmak.** Reddedildi. Tarayıcı kapatılınca olduğu gibi her açılışta şifre istenir. Ayrıca DPAPI aynı Windows hesabını kullanan uygulama kullanıcılarını birbirinden ayırmaz.

## Consequences

- Yeni tablo ve migration gerekir.
- Uygulama her açılışta şifre ister.
- Cihaz token'ının süresi dolmaz; iptal edilen kayıt yeniden onaylanırsa kopyası da yeniden tanınır.
- Kişi başına açık oturum sayısı sınırlanmaz.
- Cihaz token'ı silinirse bilgisayar yeni cihaz sayılır ve yeniden onay bekler.
- Data Protection anahtarları kaybolursa cihaz token'ları da geçersiz olur.
- `--kind desktop` komutta "Bilgisayar" demektir; uygulama için `app` yazılır.
- SignalR taşıması `Otomasyon.Web.Http`'ye taşınır ve tarayıcıyla masaüstü onu paylaşır. ADR 0014'teki "masaüstü kendi uyarlamasını yazar" ve "SignalR yalnız host `Live/` ile Web.Client'ta" cümleleri buna göre okunur.
- Başlıklı WebSocket'in Caddy arkasında çalışması henüz denenmedi.
