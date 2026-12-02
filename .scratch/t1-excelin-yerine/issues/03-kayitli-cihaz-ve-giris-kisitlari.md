# 03 – Kayıtlı cihaz ve giriş kısıtları

Status: needs-triage
Blocked by: 01, 02

## Kapsam

- Yeni cihaz ilk girişte "onay bekliyor" kaydı ve imzalı, HttpOnly bir cihaz çerezi alır.
- Yönetici Cihazlar ekranından onaylar; türünü (Telefon / Bilgisayar), opsiyonel lokasyonunu ve izinli kullanıcılarını seçer; istediğinde iptal eder.
- İsteğin kanalı cihaz kaydından okunur; onaysız cihazda yalnızca giriş ve "onay bekleniyor" ekranı çalışır.
- Kullanıcı bazında giriş kısıtları: sadece kayıtlı cihaz, sadece işyeri ağı (lokasyon IP listesi).
- Kurulumdaki ilk yönetici cihazı otomatik onaylanır.
- Onay bekleyen cihaz yöneticinin bildirimlerine düşer.

## Kabul ölçütleri

- Onaysız cihaz `/api/*` uçlarına (giriş hariç) erişemez.
- Tarayıcının user-agent'ını değiştirmek kanalı değiştirmez.
- İptal edilen cihazın açık oturumu bir sonraki istekte düşer.
- iPhone'da Safari ve ana ekrana eklenen uygulama ayrı cihaz olarak kaydedilir (manuel test).

## Bağlam

ADR 0004 · GLOSSARY: Kayıtlı Cihaz, Kanal

## Comments

**2026-12-01 — uygulandı (API + Cihazlar ekranı).** Kanal artık `DeviceRequestChannel`'dan: `otomasyon.cihaz` çerezi (Data Protection ile şifreli ve imzalı cihaz kimliği; HttpOnly, Secure, SameSite=Strict, 400 gün, her girişte yenilenir) onaylı ve kullanıcıya açık bir cihazı gösteriyorsa cihazın türü, değilse `None`; user-agent yalnızca listede cihazı tanımaya yarar. `IRequestChannel` `Task<Channels> ForUserAsync(userId)` oldu, çünkü "izinli kullanıcılar" kanalı kullanıcıya bağlıyor ve cihaz okumak veritabanı ister. Şifre doğrulanınca çerezsiz (ya da bozuk/bilinmeyen çerezli) tarayıcıya yeni "Onay bekliyor" kaydı açılır; onaysız/iptal edilmiş cihazda giriş 403 + `deviceStatus` (`Pending`/`Revoked`) döner. Hiç onaylı cihaz yokken Yönetici rolündeki bir kullanıcı doğru şifreyle girdiğinde, girdiği cihaz (yeni, onay bekleyen ya da iptal edilmiş) Bilgisayar türünde ve tüm kullanıcılara açık olarak onaylanır; adı yoksa "İlk yönetici cihazı" olur. İlk kurulum da, tüm cihazlar iptal edildikten sonra kurtarma da bu kuralla olur: yönetici herhangi bir tarayıcıdan (iptal edilmiş cihazın çerezini taşıyan dahil) girer. Onaylı tek bir cihaz bile varsa otomatik onay olmaz. Uçlar: `GET /api/devices` (Identity.Devices.View; bekleyenler önce), `GET /api/devices/assignable-users`, `POST /api/devices/{id}/approve` (ad, Telefon/Bilgisayar, opsiyonel `BranchId` doğrulamasız, tümü ya da kullanıcı listesi; düzenleme ve yeniden onay da bu uç), `POST /api/devices/{id}/revoke` (Identity.Devices.Manage). Yönetici kullandığı cihazı iptal edemez ve o cihazda kendini izinli listeden çıkaramaz. İstemcide giriş ekranı "Cihaz onay bekliyor" durumunu gösterir; 403 alan istek `/api/auth/me` ile yoklanır, oturum ölmüşse (cihaz iptali, giriş izni kaldırma) giriş ekranına dönülür. Kapsam dışı/devredilen: kullanıcı bazında "sadece kayıtlı cihaz" bayrağı yok (her cihaz zaten kayıtlı); IP/işyeri ağı ve lokasyon seçimi → 04; bekleyen cihaz bildirimi → 16 (Bekleyen İşler) / 17; Data Protection anahtarlarının kalıcılığı ve uygulama adı → 18 (anahtarlar kaybolursa tüm cihaz çerezleri geçersizleşir). iPhone Safari / ana ekran uygulamasının ayrı cihaz sayılması manuel test bekliyor.

**2026-12-02 — son inceleme düzeltmesi (ağ denetiminin sırası).** "Yalnızca işyeri ağından" denetimi artık şifre doğrulamasının hemen ardından, cihaz adımından önce çalışıyor: işyeri ağı dışından gelen bayraklı kullanıcı reddedildiğinde hiç cihaz kaydı açılmaz, `otomasyon.cihaz` çerezi verilmez ve hiç onaylı cihaz yokken bayraklı bir yönetici de dışarıdan cihazını otomatik onaylatamaz. Yanlış şifre yine 401 (ağ bilgisi sızmaz), ağ dışı yine 403. Testler `DeviceFlowApiFactory` + `X-Test-Remote-Ip` ile (`WorkNetworkDeviceTests`). 04'teki "şifre ve cihaz denetiminden sonra" sırası bununla değişti.

**2026-12-02 — güvenlik yeniden incelemesi (cihaz koruması).** Yönetici olmayan `Identity.Devices.Manage` sahibi, tüm kullanıcılara açık bir cihazı iptal edemez ya da daraltamaz; bu karar her zaman yöneticinin (aktif yönetici olmasa da). Kullanıcı listesiyle sınırlı bir cihazda ise yalnızca listede aktif bir Yönetici rolü üyesi varsa engellenir; listede yalnızca pasif yönetici olan cihaz iptal edilebilir.
