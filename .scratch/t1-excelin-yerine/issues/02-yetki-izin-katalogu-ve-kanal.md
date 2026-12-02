# 02 – Yetki: izin kataloğu, roller, kişisel izin, kanal

Status: needs-triage
Blocked by: 01

## Kapsam

- Kodda tanımlı izin kataloğu (`Modül.Özellik.İşlem`), açılışta veritabanına senkronlanır; ekranda Modül › Özellik › İşlem ağacı. Uygulamaya giriş de bir izindir (`System.Session.Login`).
- Rol izinleri ve kişisel izinler (Ver / Engelle), her biri kanal bazında (Telefon / Bilgisayar / Masaüstü uygulaması).
- Etkin izin = rollerden gelenler + Ver − Engelle (Engelle kazanır); "Etkin izinler" görünümü her iznin kaynağını gösterir.
- Lokasyon erişimi: Görüntüle / İşlem.
- Uçlarda izin kontrolü (policy) ve lokasyon kapsamı kontrolü; satış fiyatı ve maliyet görme izinleri yoksa bu alanlar yanıtlarda gizlenir.
- Başlangıç rolleri ve varsayılan izin setleri: Yönetici, Şube Sorumlusu, Satış Personeli, Depo Personeli.
- Ekranlar: Kullanıcılar, Roller & İzinler, Kişisel İzinler.
- 01'den devralınan geçici çözüm: `/api/users` uçları şimdilik Identity'nin "Yönetici" rolüyle (`IdentityModule.AdministratorRole`, `RequireRole`) korunuyor. Bu iş, onu `Identity.Users.Manage` gibi katalog izinlerine çevirir; Identity'nin rol tablosunun mu yoksa kendi rol modelimizin mi kullanılacağını burada karara bağlar.
- Rol atamaları ve rol değişiklikleri kim/ne zaman bilgisiyle kaydedilir (01'de Identity'nin kendi rol tabloları denetim alanı taşımıyor).

## Kabul ölçütleri

- Rol izni + kişisel Engelle → istek reddedilir.
- Yalnızca Telefon kanalında verilen izin Bilgisayar kanalında reddedilir.
- Bir lokasyonda yalnızca Görüntüle yetkisi olan kullanıcı orada stok hareketi yapamaz.
- Katalogda olmayan bir izin anahtarı role ya da kullanıcıya atanamaz.

## Bağlam

ADR 0004 · GLOSSARY: Rol, İzin, Kişisel İzin, Kanal

## Comments

**2026-12-01 — uygulandı (API).** İzin motoru, rol ve kişisel izin uçları; LocalDB'ye karşı 15 entegrasyon testi. Kanal testlerde `X-Test-Channel` başlığıyla seçiliyor; canlıda 03 gelene kadar her istek Bilgisayar sayılıyor. Kararlar:
- Roller Identity'nin rol tablosunda (`AppRole`, `AppUserRole`); izinler kendi tablolarımızda (`Permissions`, `RolePermissions`, `UserPermissions`). Rol, rol ataması ve izin satırları kim/ne zaman taşıyor; kaldırılan atamanın kaydı tutulmuyor (ayrı denetim kaydı yok kararı).
- Giriş izni `System.Session.Login` (üç parçalı anahtar). Tüm `/api` uçları her istekte bu izni de istiyor; izin geri alınınca açık oturum bir sonraki istekte 403 alır.
- Kişisel izinde aynı anahtar için bir kanalda Ver, başka kanalda Engelle olabilir; aynı kanalda ikisi birden olamaz.
- Yönetici rolü her açılışta kataloğun tamamını tüm kanallarda alır, izinleri ekrandan değiştirilemez; yönetici rolündekilere kişisel Engelle verilemez; son aktif yönetici rolünden çıkarılamaz ve pasife alınamaz.
- Diğer başlangıç rolleri yalnızca giriş izniyle doğar. Yeni modüller izin eklerken varsayılan rol setlerini de tanımlar (mekanizma ilk böyle izinle birlikte, 05'te eklenir).
Devredilenler: yönetim ekranları → 16; lokasyon erişimi → 04; fiyat/maliyet görünürlüğü → 05/11; lokasyonda işlem yetkisi kontrolü → 10.

**2026-12-02 — son inceleme düzeltmesi (yetki yükseltme).** Yönet izinleri artık Yönetici rolüne giden bir yol değil: `EscalationGuard` (Identity), çağıran Yönetici rolünün aktif üyesi değilse şunları 403 (`title` Türkçe gerekçe) ile reddeder: Yönetici rolünü eklemek ya da kaldırmak (rol atama ve kullanıcı oluşturma); Yönetici rolündeki bir kullanıcıyı düzenlemek, şifresini sıfırlamak, durumunu, işyeri ağı bayrağını, kişisel izinlerini, rollerini ya da lokasyon erişimini değiştirmek ("Bu işlem için yönetici olmanız gerekir."); kendisinde olmayan bir izni rol ya da kişisel izinle vermek ("Sahip olmadığınız bir yetkiyi veremezsiniz."); Yönetici rolünün izinlerini değiştirmek; Yönetici rolündeki birine açık bir cihazı iptal etmek ya da o kişiyi dışarıda bırakacak şekilde daraltmak. Kararlar: "sahip olmak" kanal kanal ölçülür (çağıranın her kanaldaki etkin izinleri; Telefon'da tutmadığı izni Telefon'a veremez); yalnızca eklenen kısım denetlenir (yeni rol, yeni anahtar ya da yeni kanal), var olanı korumak ve kaldırmak serbesttir; kişisel Engelle'yi kaldırmak da vermek sayılır (rolden gelen izni geri açtığı için). `GET /api/users/assignable-roles` yönetici olmayana yalnızca atayabileceği rolleri (Yönetici hariç) döndürür. İstemci 403 gövdesindeki `title`'ı dialoglarda gösterir. Yönetici için davranış değişmedi.
