# T1 yürütme planı (alt ajanlarla)

Spec: `.scratch/t1-excelin-yerine/spec.md` · Plan: `docs/plan/envanter-mvp-plani.md` · Terimler: `GLOSSARY.md` · Kararlar: `docs/adr/` · Kurallar: `CLAUDE.md`

Her görev bir iş maddesinin metnini taşır. "Denetleyici notları" o görev için alınmış kararlardır; iş maddesiyle çelişirlerse notlar geçerlidir.

## Global Constraints

- .NET 10 / C#. UI text Turkish, code identifiers English; domain terms and their code names come from `GLOSSARY.md`.
- Modules reach each other only through `*.Contracts` (ADR 0001); `tests/Otomasyon.ArchitectureTests` must stay green — extend it when you add a new kind of project.
- Each module owns a SQL schema named after it in lower case (`identity`, `org`, `parties`, `catalog`, `inventory`) with its own DbContext. Migrations are created with the repo-local tool: `dotnet ef migrations add <Name> --project <module project> --startup-project src/Host/Otomasyon.Api --output-dir Persistence/Migrations`; the history table lives in the module's schema. Register `AuditingInterceptor` on the DbContext; records implement `IAuditable` (Created/Updated By/At). Each module applies its migrations at startup the way `IdentityModule.InitializeIdentityModuleAsync` does.
- Permissions: register `PermissionDefinition`s in the module's DI registration with three-part PascalCase keys `Module.Feature.Action` (ADR 0004); protect endpoints with `.RequireAuthorization(PermissionPolicy.For(key))`. Every `/api` endpoint already requires `System.Session.Login`.
- 400 responses use `Results.ValidationProblem` (field → messages) with Turkish messages, like `ApiProblems` in the Identity module.
- TDD, red before green, one vertical slice at a time. Test seams: (1) the HTTP API through `tests/Otomasyon.IntegrationTests/OtomasyonApiFactory` (each test class gets its own LocalDB database; never use a bare `WebApplicationFactory<Program>`); (2) pure domain logic through unit tests in the module's test project `tests/Otomasyon.Modules.<Module>.Tests` (create it when the first unit test arrives; add it to `Otomasyon.slnx`). Run focused tests with `dotnet test --project <path>`; the full `dotnet test` must pass, with zero build warnings, before you commit.
- Package versions live only in `Directory.Packages.props`.
- UI: pages, layouts and components go in `src/Web/Otomasyon.Web.Ui` (MudBlazor once Task 16a lands); browser-specific adapters go in `src/Web/Otomasyon.Web.Client`. Screens call the API through typed clients; the API checks permissions on every request, the UI only hides what the user cannot do.
- Commit on the current branch with messages ending in `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never push.
- Record decisions you take inside the task in the issue file under `## Comments` (one short dated paragraph), the way issues 01 and 02 do.

## Task 16a: Arayüz kabuğu (MudBlazor) ve kimlik/yetki ekranları

### Denetleyici notları

- Kapsam (16'nın ilk yarısı): MudBlazor'u ekle (en güncel kararlı sürüm, `Directory.Packages.props`). `Web.Ui` içinde MudBlazor ana düzeni: üst çubuk (uygulama adı, kullanıcının tam adı ve "Çıkış" içeren kullanıcı menüsü), sol gezinme menüsü (yalnızca kullanıcının `permission` iddiası olan ekranlar görünür), Türkçe metinler. Giriş sayfasını MudBlazor ile yeniden biçimle, davranışı aynı kalsın.
- İstemcide Türkçe kültür (`tr-TR`; tarih ve sayı biçimi).
- İş 16'daki 401 maddesi: `Web.Client`'ta bir `DelegatingHandler`; `/api/auth/*` dışındaki bir çağrı 401 alırsa kimlik durumunu oturumsuz yapar, kullanıcı `/giris`'e yönlenir.
- Yönetim ekranları (iş 02'den devralındı; API zaten var, yeni API yazma):
  - **Kullanıcılar:** liste; yeni kullanıcı (rol seçerek); kartı düzenle; aktif/pasif; şifre sıfırla; rolleri ata. `Identity.Users.View` görür, `Identity.Users.Manage` değiştirir.
  - **Roller & İzinler:** rol listesi, yeni rol, izin ağacı Modül › Özellik › İşlem × kanal (Telefon/Bilgisayar/Masaüstü) onay kutuları. Yönetici rolü salt okunur gösterilir. `Identity.Roles.Manage`.
  - **Kişisel İzinler:** bir kullanıcının Ver/Engelle kayıtları kanal bazında; "Etkin izinler" görünümü bir kanal seçilerek açılır, kaynaklar Türkçe yazılır ("Rol: Depo Personeli", "Kişisel: Ver", "Kişisel: Engelle").
- API çağrıları `Web.Client`'taki tipli istemcilerle yapılır; arayüzleri `Web.Ui`'de durur (masaüstü uygulaması kendi uygulamasını verecek). Sözleşme türleri `Otomasyon.Modules.Identity.Contracts`'tan gelir.
- Kapsam dışı (16b'ye kalır): DIA tarzı ana sayfa kutucukları, favoriler, Bekleyen İşler, kamera ile tarama, mobil alt çubuk, PWA ayarları. Ana sayfa şimdilik sade kalır.
- Test: kullanıcıyla anlaşma gereği ekranlar otomatik test edilmez; denetleyici tarayıcıda elle doğrular. Sen derleme ve tüm testleri yeşil tut, raporuna elle denenmesi gereken akışları yaz. API'ye dokunman gerekirse o değişiklik TDD ile, entegrasyon testiyle gelir.

### İş maddesi (issues/16-arayuz-kabugu-ve-ana-sayfa.md)


Status: needs-triage
Blocked by: 02

#### Kapsam

- MudBlazor ile kabuk (Otomasyon.Web.Ui içinde): üst çubukta global arama + kamera, lokasyon seçici, bildirim zili, kullanıcı menüsü.
- DIA'dan uyarlanmış ana sayfa: yetkiye ve kanala göre süzülen kutucuk grupları (Stok, Depo İşlemleri, Müşteri, Tanımlar/Sistem); Favori Ekranlar ve Favori Raporlar panelleri (yıldızla eklenir).
- Mobilde alt çubuk (Ara / Tara / Görevler / Menü) ve tek "Tara" butonu (zxing-wasm; raf QR'ı → raf içeriği, barkod veya iç kod → ürün).
- Her belge türü için Liste / Ayrıntılı Liste kalıbı.
- Türkçe kültür (tarih, sayı biçimi) ve PWA kurulumu.
- Sayfa açıkken bir API çağrısı 401 alırsa (oturum süresi doldu, kullanıcı pasife alındı, şifresi sıfırlandı) istemci girişe yönlenir. 01, girişe yönlendirmeyi yalnızca sayfa açılırken yapıyor; bu, API çağıran ilk sayfayla birlikte bir HttpClient işleyicisiyle eklenir.

#### Kabul ölçütleri

- Yetkisi olmayan kutucuk görünmez; telefonda yalnızca Telefon kanalındaki izinler dikkate alınır.
- iPhone'da kamerayla tarama HTTPS üzerinde çalışır (manuel test; geliştirmede geçici HTTPS tüneli).

#### Bağlam

ADR 0004 · GLOSSARY: Kanal

## Task 03: Kayıtlı cihaz ve giriş kısıtları

### Denetleyici notları

- Kanal artık cihazdan okunur: `DefaultRequestChannel`'ın yerine, imzalı ve HttpOnly bir cihaz çerezinden (`otomasyon.cihaz`, ASP.NET Core Data Protection ile, Secure, SameSite=Strict, uzun ömürlü) cihaz kaydını bulan bir `IRequestChannel` gelir. Onaysız ya da bilinmeyen cihaz `Channels.None` döner; böylece giriş izni dahil hiçbir izin geçmez.
- Akış: Şifre doğrulandığında cihaz çerezi yoksa yeni bir "Onay bekliyor" cihaz kaydı açılır ve çerez yazılır. Cihaz onaylı değilse giriş 403 döner ve gövdede bekleyen cihaz durumu yer alır (istemci "Cihaz onay bekliyor" ekranı gösterir).
- Yönetici onayı (`Identity.Devices.Manage`): tür (Telefon/Bilgisayar), ad, opsiyonel lokasyon kimliği (doğrulaması 04'te), izinli kullanıcılar (tümü ya da liste), iptal. Cihaz listesini ve bekleyenleri görme `Identity.Devices.View`.
- Bir cihaz, izinli kullanıcılar listesindeyse yalnızca o kullanıcılar için geçerlidir; "yalnızca işyeri bilgisayarından giriş" bu listeyle sağlanır. Kullanıcı bazında ayrı bir "sadece kayıtlı cihaz" bayrağı yok, çünkü her cihaz zaten kayıtlı olmak zorunda.
- İlk kurulum: Hiç onaylı cihaz yokken ilk yöneticinin ilk başarılı girişindeki cihaz otomatik onaylanır ve Bilgisayar türünde olur.
- İptal edilen cihazın açık oturumu bir sonraki istekte düşer: kanal None olduğu için giriş izni geçmez.
- IP listesi ve kullanıcının "işyeri ağı" kısıtı lokasyonlarla birlikte 04'e taşındı; bu görevde yok.
- Testler: `HeaderRequestChannel` test geçersiz kılması (override), kanal seçmesi gereken mevcut testlerde kalır. Cihaz akışı testleri, geçersiz kılma yapmayan bir fabrika çeşidiyle gerçek çerez akışını kullanır (`OtomasyonApiFactory`'ye bir seçenek ekle ya da alt sınıf yaz).
- Ekranlar: 16a'nın kabuğunda **Cihazlar** ekranı (bekleyenler üstte, onayla/iptal et) ve istemcide "Cihaz onay bekliyor" durumu.

### İş maddesi (issues/03-kayitli-cihaz-ve-giris-kisitlari.md)


Status: needs-triage
Blocked by: 01, 02

#### Kapsam

- Yeni cihaz ilk girişte "onay bekliyor" kaydı ve imzalı, HttpOnly bir cihaz çerezi alır.
- Yönetici Cihazlar ekranından onaylar; türünü (Telefon / Bilgisayar), opsiyonel lokasyonunu ve izinli kullanıcılarını seçer; istediğinde iptal eder.
- İsteğin kanalı cihaz kaydından okunur; onaysız cihazda yalnızca giriş ve "onay bekleniyor" ekranı çalışır.
- Kullanıcı bazında giriş kısıtları: sadece kayıtlı cihaz, sadece işyeri ağı (lokasyon IP listesi).
- Kurulumdaki ilk yönetici cihazı otomatik onaylanır.
- Onay bekleyen cihaz yöneticinin bildirimlerine düşer.

#### Kabul ölçütleri

- Onaysız cihaz `/api/*` uçlarına (giriş hariç) erişemez.
- Tarayıcının user-agent'ını değiştirmek kanalı değiştirmez.
- İptal edilen cihazın açık oturumu bir sonraki istekte düşer.
- iPhone'da Safari ve ana ekrana eklenen uygulama ayrı cihaz olarak kaydedilir (manuel test).

#### Bağlam

ADR 0004 · GLOSSARY: Kayıtlı Cihaz, Kanal

## Task 04: Lokasyon ve cari

### Denetleyici notları

- Organization modülü (`org` şeması): tek bir Firma kaydı açılışta oluşturulur, her kayıt `CompanyId` taşır. Lokasyon: kod, ad, tür (Mağaza/Depo), izinli IP aralıkları, Ayrılanlar alanı açık mı. API ve ekran: `Organization.Branches.View`, `Organization.Branches.Manage`. Diğer modüller lokasyonları `Organization.Contracts`'taki bir arayüzle okur (var mı, adı ne, IP aralıkları neler).
- Özel alanların (Gelenler, Gidecekler…) oluşturulması rafların geldiği 09'a taşındı; 09 lokasyonları `Organization.Contracts` üzerinden okuyup eksik alanları açar. Bu görevde olay altyapısı kurma.
- Parties modülü (`parties` şeması): minimal Cari kartı (otomatik kod `C-000001`, unvan, tür Firma/Şahıs, VKN/TCKN, vergi dairesi, telefon, e-posta, adres, müşteri/tedarikçi işaretleri, aktif). VKN 10 hane, TCKN 11 hane ve resmi kontrol hanesi algoritmalarıyla doğrulanır (saf fonksiyon, birim testli). Yazdıkça arama `GET /api/parties?q=` (en az 3 karakter). İzinler: `Parties.Parties.View`, `Parties.Parties.Manage`. Ekran: Cari Kartlar.
- 02'den devralınan lokasyon erişimi: kullanıcı × lokasyon = Görüntüle / İşlem. Kayıt Identity modülünde; lokasyon kimlikleri `Organization.Contracts` ile doğrulanır. `Identity.Contracts`'a diğer modüllerin soracağı `IBranchAccess` (`CanViewAsync` / `CanOperateAsync(userId, branchId)`) eklenir. Kullanıcılar ekranına lokasyon erişimi bölümü eklenir.
- 03'ten devralınan IP kuralı: kullanıcı kartına "Yalnızca işyeri ağından" bayrağı. İşaretliyse giriş yalnızca herhangi bir lokasyonun izinli IP aralığından kabul edilir. İstemci IP'si `HttpContext.Connection.RemoteIpAddress`'ten okunur; ters vekil başlıkları 18'de açılacak.
- 02'den devralınan varsayılan rol setleri (05 yerine burada, çünkü izin ekleyen ilk modül bu): `PermissionDefinition`'a opsiyonel varsayılan rol adları eklenir. Katalog senkronu yeni bir izni yalnızca ilk eklendiğinde bu rollere verir. Bu görevin izinleri için: Lokasyon ve Cari görüntüleme tüm başlangıç rollerine; Cari yönetimi Şube Sorumlusu ve Satış Personeli'ne. Yönetici zaten her şeyi alır.

### İş maddesi (issues/04-lokasyon-ve-cari.md)


Status: needs-triage
Blocked by: 02

#### Kapsam

- Organization: Firma (her kayıtta CompanyId) ve Lokasyon (Mağaza/Depo tipi, izinli IP listesi, Ayrılanlar alanı açık mı).
- Lokasyon açılınca Inventory modülü o lokasyonun özel alanlarını (Gelenler, Gidecekler, Ayrılanlar, Hasarlı, Yoldaki) bir entegrasyon olayıyla oluşturur.
- Parties: minimal Cari kartı (kod, unvan, tür, VKN/TCKN, vergi dairesi, telefon, e-posta, adres, müşteri/tedarikçi işaretleri, aktif).
- Yazdıkça cari arama ucu; Cari Kartlar ekranı.
- 02'den devralınan: kullanıcı × lokasyon erişimi (Görüntüle / İşlem). Kayıt Identity modülünde (`UserBranchAccess`), lokasyon kimlikleri Organization.Contracts üzerinden doğrulanır; diğer modüller erişimi Identity.Contracts'taki bir arayüzle sorar (ör. `IBranchAccess.CanOperateAsync(userId, branchId)`).

#### Kabul ölçütleri

- Mağaza ve Depo 1 tanımlanabilir; ikisinde de özel alanlar otomatik bulunur.
- Yönetici bir kullanıcıya lokasyon bazında Görüntüle ya da İşlem erişimi verebilir; olmayan bir lokasyon kimliği reddedilir.
- Cari araması 3 harften sonra 300 ms altında öneri döner.
- VKN 10, TCKN 11 hane olarak doğrulanır.

#### Bağlam

GLOSSARY: Lokasyon, Alan, Cari

## Task 05: Katalog çekirdeği

### Denetleyici notları

- Catalog modülü (`catalog` şeması). Kategori ağacı ve özellik şablonu (özellik adı, birim, tip sayı/metin, ana koda dahil mi, aranır mı); marka; birim ve ürün birimi katsayısı; Ana Kod (kanonik kod, kategori, özellik değerleri; sayısal değerler sorgulanabilir); Stok Kartı (iç kod, marka, tam kod, normalize tam kod, ad, takip tipi yok/lot/seri, tercih edilen tedarikçi = Parties.Contracts ile doğrulanan cari kimliği, opsiyonel liste fiyatı + döviz, not, aktif/pasif); birden çok barkod ve alternatif kod; lokasyon bazında min/maks (lokasyonlar `Organization.Contracts` ile doğrulanır).
- İç kod: kategori öneki + 6 haneli sıra (`RLM-000123`). Kategori başına sıra sayacı eşzamanlılıkta çakışmaz; LocalDB entegrasyon testiyle kanıtlanır.
- Normalize (saf fonksiyon, birim testli): kültürden bağımsız büyük harf; boşluk, `-` ve `.` silinir; iki rakam arasındaki `/` ve inç kesri korunur. Örnekler: `6204-2RSH` → `62042RSH`, `62/22` korunur ve `6222` ile aynı olmaz, Türkçe kültürde `i` → `I`.
- Fotoğraf: bu görevde yok, 16b sonrasına bırakıldı. Kartta alan bile açma; iş maddesine not düş.
- İzinler: `Catalog.Products.View`, `Catalog.Products.Manage`, `Catalog.Definitions.Manage` (kategori, marka, birim) ve `Inventory.Price.View` (liste fiyatını görme; yoksa fiyat yanıtta `null`). Varsayılan rol setleri: Products.View tüm başlangıç rollerine, Price.View Şube Sorumlusu ve Satış Personeli'ne.
- Ekranlar (16a kabuğunda): Ürün Kartları (liste, filtre, kart düzenle, barkod/alternatif kod), Ana Kodlar, Kategoriler & Özellik Şablonları, Markalar, Birimler.
- Eşdeğerlik, ek kod ayrıştırma ve kayış profilleri bu görevde yok (06/07). `Product`'ta eşdeğerlik alanları da açma.

### İş maddesi (issues/05-katalog-cekirdegi.md)


Status: needs-triage
Blocked by: 02

#### Kapsam

- Kategori ağacı: kod öneki, özellik şablonu (hangi özellikler tutulur, hangileri ana kodu oluşturur, hangileri aranır), muhafaza takibi, hedef ay (varsayılan 3), eşdeğerlik modu (otomatik / elle).
- Marka; Birim ve ürün birimi katsayısı.
- Ana Kod: kanonik kod, kategori, özellik değerleri (sayısal değerler aranabilir).
- Stok Kartı: iç kod üretimi (`RLM-000123`), marka, tam kod, normalize tam kod, ad, takip tipi (yok / lot / seri), tercih edilen tedarikçi, opsiyonel liste fiyatı (dövizli), not, opsiyonel fotoğraf (sunucu diskinde), aktif/pasif; birden çok barkod ve alternatif kod.
- Lokasyon bazlı min/maks.
- Ekranlar: Ürün Kartları, Ana Kodlar, Kategoriler & Özellik Şablonları, Markalar, Birimler.

#### Kabul ölçütleri

- İç kod kategori önekiyle ve çakışmasız üretilir (eşzamanlı iki kayıtta bile).
- Pasif kart aramada görünür, yeni girişe kapalıdır.
- Aynı barkod iki karta verilemez.
- Normalize: büyük harf kültürden bağımsızdır (Türkçe kültürde `i` → `I`, `İ` değil); boşluk, `-` ve `.` silinir; iki rakam arasındaki `/` ve inç kesri korunur (`62/22` ≠ `6222`).
- Liste fiyatı yalnızca satış fiyatı görme iznine (`Inventory.Price.View`) sahip olana görünür; izin bu işle kataloğa eklenir (02'den devralındı).
- Bir modül izin tanımlarken o iznin varsayılan olarak hangi başlangıç rollerine verileceğini de belirtebilir; katalog senkronu yeni izni yalnızca ilk eklendiğinde bu rollere verir (02'den devralındı).

#### Bağlam

GLOSSARY: Stok Kartı, Ana Kod, Tam Kod, İç Kod, Marka

## Task 06: Kayış profilleri

### Denetleyici notları

- Modül ve şema: Catalog (`catalog` şeması), mevcut `CatalogDbContext`; yeni modül ya da yeni proje yok. Yeni kod `src/Modules/Catalog/Otomasyon.Modules.Catalog` içinde, sözleşme türleri `...Catalog.Contracts` içinde, birim testleri mevcut `tests/Otomasyon.Modules.Catalog.Tests` içinde. Yeni migration: `AddBeltProfiles` (repo-yerel `dotnet ef` aracıyla, geçmiş tablosu `catalog` şemasında).
- Mevcut yapıyı yeniden kullan: `BaseCode` (kanonik kod, kategori, benzersiz indeks `(CompanyId, CategoryId, CanonicalCode)`), `ProductAltCode` (`AltCodeKind.Inch` zaten var), `Category`, `CodeNormalizer`, `ApiProblems`, `DefinitionRules`, `AuditingInterceptor`. `Product`'a alan ekleme; eşdeğerlik alanı da açma (07).
- Eklenecek varlıklar:
  - `BeltProfile` (`IAuditable`, `CompanyId`): `Code` (yazıldığı gibi, ör. `SPC`, `BX`, `8M`, `PK`), `CanonicalCode` (`CodeNormalizer.Normalize`; `(CompanyId, CanonicalCode)` benzersiz), `Kind` (Klasik / Dar / Triger / PolyV), `Structure` (Düz / Dişli; triger ve poly-V için boş olabilir), `TopWidthMm` (decimal 6,2, boş olabilir), `HeightMm`, `DefaultLengthType` (Li / Lw / La; triger için boş = adım boyu, dönüşüm yok), `EffectiveOffsetMm` (Lw − Li) ve `OuterOffsetMm` (La − Li) (decimal 7,2; boş olabilir), `IsActive`, `Note`.
  - `BeltProfileEquivalence`: eş profil çifti (B≈BX, SPB≈XPB), sırasız çift tek satır (`ProfileAId < ProfileBId` kontrol kısıtı), kayıt türü her zaman Koşullu. 06 yalnızca veriyi tutar ve ekrandan düzenletir; eşdeğerlik hesabına katmak 07'nin işi.
  - `BeltSpec` (`BaseCode` ile 1:1, anahtar `BaseCodeId`, silme zinciri): `ProfileId` (FK, restrict), `ReferenceLengthMm` (int; profilin varsayılan tipinde, en yakın mm'ye yuvarlanmış), `RibCount` (poly-V), `WidthMm` (triger). İndeks `(ProfileId, ReferenceLengthMm)`; 08'in ölçü araması bunun üzerinde çalışır. Kayış verisi `BaseCodeValue` özellik şablonuna yazılmaz (aşağıda "Çelişkiler").
  - `Category.CodeScheme` (Standart = 0, Kayış = 1; sütun varsayılanı 0). Kategori ağacında kalıtılmaz; yeni alt kategori ekranda üstünün şemasını varsayılan alır. Ana kodu olan kategorinin şeması değiştirilemez (409/400, öneki gibi).
- Kayış boyutu çözümleme: saf, kültürden bağımsız, veritabanına dokunmayan iç fonksiyonlar (`BeltCodeParser`, `BeltLength`, `BeltCodeFormatter`); profil tablosu bir `IReadOnlyList<BeltProfileInfo>` olarak parametre gelir. Çözümleme **ham metin** üzerinde yapılır, `CodeNormalizer`'dan önce: normalizer boşluk, `-`, `.` siler, oysa `1200-8M-30`, `17x1350`, `B 1350` bu işaretlerle anlam kazanır. Büyük harf yapma `ToUpperInvariant` ile (`Li` → `LI`, Türkçe kültürde `Lİ` olmamalı; test et).
  - Kabul edilen yazımlar, sonuç türü ve kanonik kod (kanonik kod = profil + uzunluk, uzunluk profilin varsayılan tipine çevrilmiş, sonuna o tip eklenmiş):
    - `SPC 5300 Lw`, `SPC5300`, `spc-5300-lw`, `SPC 5300 Ld` (Ld = Lw) → V kayış, profil `SPC`, 5300 mm, kanonik `SPC5300LW`. Tip yazılmazsa profilin varsayılanı kullanılır, sonuç `LengthTypeExplicit = false` taşır (08 diğer tipleri yorumlamak için bunu kullanır).
    - `B 1350 Li` → `B1350LI`; `BX 1350` → `BX1350LI` (BX varsayılanı Li).
    - Farklı tip: SPC profilinde `Lw − Li = d` ise `SPC (5300 − d) Li` → `SPC5300LW`. Birim testleri sabit bir test profil tablosuyla çalışır (gerçek fark değerlerini koda yazma); `La` için de aynısı.
    - `6PK1200`, `6 PK 1200` → poly-V, 6 kanal, profil `PK`, 1200 mm, kanonik `6PK1200`.
    - `1200-8M-30`, `1200 8M 30` → triger, uzunluk 1200, profil `8M`, genişlik 30, kanonik `12008M30`.
    - `17x1350`, `17 X 1350`, `17×1350`, `16,3x1350` (`,` ve `.` ondalık) → **ana kod değil, ölçü sorgusu** (`SizeQuery`: üst genişlik, uzunluk). `BeltSizeQuery` ayrı bir sonuç türüdür; kaydetme uçları reddeder, arama kullanır.
    - `B53` gibi harf + 3 haneden az rakam (uzunluk < 250 mm) → `InchDesignation`; ana kod sayılmaz, kayıtta "bunu Alternatif Kod (Inç) olarak girin" iletisiyle 400. Çevrilmez.
    - Tanınmayan profil, bilinmeyen tip (`B 1350 Lx`), eksik uzunluk, makul aralık dışı uzunluk (250–30000 mm) → `Unrecognized`, Türkçe neden.
    - Profil eşleşmesi en uzun koddan başlar (`BX` önce `B`, `XPB` önce `PB` benzeri çakışmalar, `3V`/`5V`).
  - Dönüşüm: `ToReference(length, from, profile)` = `length − offset(from) + offset(reference)` (Li = 0 ofset); gerekli fark boşsa sonuç `null` ve çağıran "Bu profil için Li↔Lw↔La farkı girilmemiş" der. Yuvarlama: `MidpointRounding.AwayFromZero`, mm'ye. Tersi için `AllTypes(spec, profile)` (Li, Lw, La üçlüsü, 08'in tip etiketi için).
  - Birim testleri (TDD, `BeltCodeParserTests`, `BeltLengthTests`, `BeltCodeFormatterTests`): yukarıdaki her satır; `SPC 5300 Lw` = `SPC5300`; farklı tipten aynı kanonik; Türkçe kültürde `Li`; `B53` ana kod değil; `1200-8M-30` ile `1200 8M 30` aynı; boşluk/tire/büyük-küçük harf varyasyonları; yuvarlama; boş fark → `null`.
- Ana kod kaydı (`BaseCodeEndpoints.ApplyAsync`): kategorinin `CodeScheme`'i Kayış ise `Code` ham metin olarak çözümlenir; `CanonicalCode` normalizer yerine `BeltCodeFormatter`'dan gelir, `BeltSpec` yazılır, çözümlenemeyen kod 400 (`code` alanı, Türkçe ileti), aynı kanonik koda çıkan ikinci kod mevcut "bu ana kod zaten var" benzersiz-indeks hatasını verir. Standart kategoride davranış aynen kalır. Bu dalı `BaseCodeEndpoints`'in içine gömme: iç bir servise koy (ör. `BaseCodeCanonicalizer.ResolveAsync(category, code)` → kanonik kod + isteğe bağlı `BeltSpec`) ki 07'deki çıkarımda tek çağrı taşınsın. `BaseCodeSummary`'ye sona eklenen isteğe bağlı `Belt` (`BeltSpecSummary`: profil kimliği ve kodu, referans uzunluk, tip, Li/Lw/La üçlüsü) alanı gelir.
- Profil düzenleme korumaları: kullanılan (en az bir `BeltSpec`'i olan) profilin kodu, varsayılan uzunluk tipi, Li/Lw/La farkları ve türü değiştirilemez (kanonik kodları ve referans uzunlukları bozulur); yalnızca açıklama, üst genişlik/yükseklik, yapı, aktiflik, eş profiller değişir. Kullanılan profil silinemez, pasife alınır. Pasif profil yeni ana kodda kabul edilmez, aramada çözülmeye devam eder.
- Varsayılan profil listesi: kullanıcının ek kod listesi (`ek-kodlar-SuffixListesi.xlsx`) repoda yok. Otomatik tohumlama yapma (her test veritabanına karışır). Bunun yerine `POST /api/belt-profiles/load-defaults` (idempotent; yalnızca eksik kodları ekler): Z, A, B, C, D, E; SPZ, SPA, SPB, SPC; XPZ, XPA, XPB, XPC; ZX, AX, BX, CX; `3M`, `5M`, `8M`, `14M`; PH, PJ, PK, PL, PM. Üst genişlik/yükseklik ISO standart değerleri; Li/Lw/La farkları **boş** bırakılır (uydurma değer yazma), sahibi girer. Gerçek liste gelince 13'ün Excel içe aktarımıyla yüklenir.
- Arama: bu işte gerekli olan (kabul ölçütlerini karşılar):
  - `GET /api/belt-codes/parse?text=` (`Catalog.Products.View`): çözümleme sonucunu döner (tür, profil, referans uzunluk, Li/Lw/La, kanonik kod, nedeni). Ekran önizlemesi bunu kullanır.
  - `GET /api/base-codes?q=`: kayış kategorilerinde `q` kayış koduysa kanonik koda eşitlikle bulunur (`SPC5300` ve `SPC 5244 Li` aynı ana kodu getirir); `q` ölçü sorgusuysa referans uzunluğu eşit ve profil üst genişliği eşit olan tüm kayış ana kodları gelir (`17x1350` → `B 1350 Li` ve `BX 1350 Li`, düz ve dişli birlikte). Üst genişliğe göre profil kimlikleri seçilip `(ProfileId, ReferenceLengthMm)` indeksiyle sorgulanır; `LIKE %x%` kullanılmaz.
  - `GET /api/products?q=`: aynı kayış çözümlemesinden gelen ana kodların kartları, mevcut `q` eşleşmelerine eklenir (union); `17x1350` `B 1350 Li` ve `BX 1350 Li` kartlarını getirir.
- Arama için 08'e kalanlar (06'da yok): yazdıkça tamamlama, katmanlı sıralama, bellekteki arama dizini, tip yazılmadığında "varsayılan tip önce, diğer tiplere çevrilmiş karşılıklar sonra (tip etiketiyle)" sıralaması, ek kod filtre çipleri ve ölçü filtresi, stok kolonları, 300 ms ölçümü. 06 bunlara şunları hazır bırakır: `BeltCodeParser` (`LengthTypeExplicit` ve ölçü sorgusu ayrımıyla), `BeltLength.AllTypes`, `(ProfileId, ReferenceLengthMm)` indeksi, profil tablosunu `BeltProfileInfo` listesi olarak okuyan iç bir kaynak (dizin ve olay güncellemesi 08'de).
- İzinler (yeni anahtar yok): profil listesi ve çözümleme `Catalog.Products.View`; profil ekleme/düzenleme/pasife alma/varsayılanları yükleme `Catalog.Definitions.Manage` (plan Kayış Profilleri'ni "Tanımlar" altında sayar); kayış ana kodu girmek mevcut `Catalog.Products.Manage`. Excel için `*.Import`/`*.Export` anahtarları 13'te gelir. Varsayılan rol ayarı değişmez.
- Ekranlar (`Web.Ui`, tipli istemci `ICatalogClient` / `HttpCatalogClient` genişler): yeni **Kayış Profilleri** sayfası (Katalog menüsü altında; liste + düzenleme penceresi: kod, tür, yapı, üst genişlik, yükseklik, varsayılan uzunluk tipi, Lw−Li ve La−Li farkları, eş profiller, pasif; "Standart profilleri yükle" düğmesi); **Kategoriler** sayfasına "Kod şeması" (Standart / Kayış) seçimi; **Ana Kodlar** sayfasında kayış kategorisi seçilince özellik değeri editörü yerine tek kod alanı + 300 ms bekleme süreli canlı önizleme ("Profil SPC · Lw 5300 · Li … · La …") ve listede profil/uzunluk/tip sütunları. Ürün Kartları sayfası değişmez (`q` aynı uca gider). Ondalık alanlarda (üst genişlik, farklar) 05'te bulunan tr-TR ondalık virgül hatasına dikkat et (fiyat alanındaki düzeltmeyi kullan). Ekranlar otomatik test edilmez; sen derleme ve tüm testleri yeşil tut, raporuna denetleyicinin elle deneyeceği akışları yaz.
- Kapsam dışı: eşdeğerlik anahtarı, ek kod ayrıştırma ve sözlük, ana kod eşleri, kart istisnaları, eş profillerin eşdeğerlik hesabına katılması (07); katmanlı/yazdıkça arama, bellek dizini, ölçü filtresi arayüzü, stok kolonları (08); Excel içe/dışa aktarım ve `*.Import/*.Export` izinleri (13); ürün kartı kaydında ana kodun tam koddan türetilmesi; `ProductWriter`/`CategoryWriter` çıkarımı (aşağıda "Denetleyici ekleri"); kayış kategorilerini tohumlama; inç → mm çevirisi.
- Test noktaları:
  1. Saf birim testleri `tests/Otomasyon.Modules.Catalog.Tests` içinde (yukarıdaki liste, önce kırmızı).
  2. API + LocalDB entegrasyonu `OtomasyonApiFactory` ile (`tests/Otomasyon.IntegrationTests`, `BeltProfileTests` ve `BeltBaseCodeTests`): profil ekle/düzenle/pasif, yinelenen kod → 400/409 (`ApiProblems.UniqueIndex`), kullanılan profilin ofsetini/tipini değiştirme reddi, `load-defaults` idempotent, izinler (View görür ama yönetemez; Definitions.Manage yönetir; izinsiz 403), kayış kategorisinde `SPC 5300 Lw` kaydı sonra `SPC5300` ve `SPC 5244 Li` → "zaten var", çözümlenemeyen ve `B53` kodu → 400 Türkçe ileti, Standart kategoride `6004` davranışı aynı, `17x1350` ile base-codes ve products aramaları (`B 1350 Li` + `BX 1350 Li`), `SPC5300` araması, kategori şeması ana kod varken değişmez. Test verisi `CatalogTestData` üzerine.
  3. Mimari testler yeşil kalır; yeni proje yok.
- Bitince `issues/06-kayis-profilleri.md` Comments bölümüne tarihli uygulama notu ekle (kararlar: `CodeScheme`, `BeltSpec` tablosu, varsayılan liste düğmesi, Excel'in 13'e bırakılması, `17x1350` aramasının 06'da ana kod ve kart düzeyinde olması).

### Çelişkiler ve çözümleri

- **Excel içe/dışa aktarım (kabul ölçütü 4) ↔ iş 13.** 13 "kayış profilleri" şablonunu zaten kapsıyor ve ClosedXML repoda henüz yok. Çözüm: 06 tabloyu doğal anahtarı (`Code`) ve düz sütunlarıyla bırakır; Excel akışı ve kabul ölçütü 13'e taşınır, 06'nın Comments bölümüne ve 13'e not düşülür.
- **`17x1350` araması (kabul ölçütü 2) ↔ arama 08'in işi.** Çözüm: 06'da ana kod ve kart listesi uçlarında `q` kayış-farkındalıklı olur (yukarıda), katmanlı arama 08'de.
- **Normalizer ↔ kayış kodu.** `CodeNormalizer` boşluk, `-`, `.` siler; kayış çözümlemesi bunlara muhtaç. Çözüm: çözümleme ham metinde, kanonik kod `BeltCodeFormatter`'dan; `Product.NormalizedDesignation` aynı kalır (`B 1350 Li` → `B1350LI`, `SPC5300` → `SPC5300`, ikisi `SPC5300LW` ile aynı olmaz; kartlar arası eşitlik 07'nin ayrıştırmasıyla çözülür, 06 yalnızca ana kodu kanonikleştirir).
- **Plan/05: V kayış özellik şablonu "profil + uzunluk + uzunluk tipi" ↔ tip güvenli kayış tablosu.** Çözüm: kayış ölçüleri `BeltSpec`'te (indeksli, dönüşüme uygun) tutulur; kayış kategorisinin `AttributeDefinition` şablonu ana kod için kullanılmaz. Kategoriyi kayış olarak işaretleyecek alan şu an yok; `Category.CodeScheme` eklenir.
- **Eş profiller: plan "Ana kod eşleri ve kuralları (07)" altında sayıyor, iş 06 profil tablosuna koyuyor.** Çözüm: veri 06'da (`BeltProfileEquivalence`), hesaba katılması 07'de.
- **Varsayılan uzunluk tipi yalnızca klasik (Li) ve dar SP (Lw) için tanımlı.** Triger ve poly-V için karar yok; öneri S3'te.
- **Ek kod listesi ve Li/Lw/La fark değerleri repoda yok** (iş 07 de aynı dosyayı bekliyor). Çözüm: değer uydurmadan boş bırak, S1.
- **Ana kod türetme (iş 07, not 2).** 06'da yalnızca ana kodun kendi metninden `BeltSpec` türetilir; kartın `BaseCodeId`'sinin tam koddan türetilmesi 07'ye kalır, 06 çözümleyiciyi bunun için hazır bırakır.

### İş maddesi (issues/06-kayis-profilleri.md)


Status: needs-triage
Blocked by: 05

#### Kapsam

- Kayış Profilleri tablosu: profil, tür (klasik / dar / triger / poly-V), yapı (düz / dişli), üst genişlik, yükseklik, varsayılan uzunluk tipi (klasik: Li, dar SP: Lw), Li↔Lw↔La farkları, eş profil (B≈BX, SPB≈XPB koşullu).
- Ana kod: V kayışta profil + uzunluk + uzunluk tipi; trigerde profil + uzunluk + genişlik; poly-V'de kanal sayısı + profil + uzunluk.
- Ayrıştırılacak yazımlar: `SPC 5300 Lw`, `SPC5300`, `B 1350 Li`, `BX 1350`, `17x1350`, `6PK1200`, `1200-8M-30`.
- Uzunluk tipi yazılmazsa profilin varsayılan tipi kullanılır; diğer tiplere tablodaki farklarla çevrilir.
- Kullanıcının ek kod listesindeki kayış satırları (A, B, SPZ, HTD, 8M…) bu tabloya taşınır; malzeme (PU, PVC) ve açık uç (L) kayış eki olarak kalır.
- İnç gösterimi (B53) alternatif kod olarak girilir.

#### Kabul ölçütleri

- `SPC 5300 Lw` ile `SPC5300` aynı ana kodu verir.
- `17x1350` araması `B 1350 Li` (düz) ve `BX 1350 Li` (dişli) kartlarını getirir.
- Farklı uzunluk tipiyle yazılmış aynı kayış, tablodaki farka göre aynı ana koda çevrilir.
- Profil tablosu Excel'le içe ve dışa aktarılabilir.

#### Bağlam

ADR 0002 · GLOSSARY: Kayış Profili, Uzunluk Tipi

## Sıra notu (2026-12-06)

07'den sonra sıra **09 → 10 → 08** (iş sahibi kararı, 08 brifi "Sahip kararları" S2 b: 08 bölünmez, 09 ve 10'dan sonra bütün olarak yapılır). Issue 08 "Blocked by: 07, 09, 10". 09 uygulandı (`d7bcd4e..19854ec`); brif ve rapor `.superpowers/sdd/execution-plan/task-09-brief.md`, `task-09-report.md`.

## Task 08: Arama ve Raf Sorgula

Brif: `.superpowers/sdd/execution-plan/task-08-brief.md`; sahip kararları S1–S5, iki okuma kararı (2026-12-06) ve 2026-12-08 stok sütunu kararı (S6'yı geçersiz kılar) bağlayıcıdır. Rapor: `.superpowers/sdd/execution-plan/task-08-report.md`. Commit'ler `05d2779..` sonrası "Issue 08 step 1–12".

### Denetleyici notları

- Modül: Catalog (`Search/`, `Equivalence/`), sözleşmeler `SearchContracts.cs`. Yeni proje yok. Tek migration `AddAttributeSizeRole`. Inventory'ye yalnız dev-only `POST /api/dev/stock/seed` eklendi. Identity'ye `GET /api/devices/current` eklendi. `IProductCatalog.FindByCodeAsync` tohum içindir.
- Adımlar:
  1. İki okuma (`ParseReadings`).
  2. Kategorisiz sorgu okuma (`QueryReader`).
  3. Ölçü/kayış/kimlik anahtarları.
  4. `SizeRole`.
  5. Bellek dizini (ADR 0008).
  6. Katmanlar, sıra, sayfa.
  7. Stok birleştirme.
  8. API ve okuma genişletmeleri.
  9. Cihaz lokasyonu ve dev tohumu.
  10. 50.001 kartlık kıyas.
  11. Ekranlar: `/urun-ara`, `/raf-sorgula`, "Stok" menüsü, ürün formunda iki okuma.
  12. Belgeler: issue 08/07 notları, GLOSSARY "Okuma", ADR 0008.
- Ekran istemcileri:
  - `ISearchClient` (arama, `resolve`, kart, cihaz);
  - `IStockClient` (ürün stoğu, raf içeriği);
  - `IInventoryClient.ResolveBinAsync`;
  - `ICatalogClient` büyütülmedi.
- Lokasyon (S5) `LocationPreference` ile çalışır: tarayıcıda hatırlanan seçim, yoksa cihaz, yoksa tüm lokasyonlar. Ürün Ara'nın lokasyon listesi `GET /api/stock/branches`'tan gelir (`Inventory.Stock.View`); `Inventory.Bins.View` yalnız raf bağlantılarını açar (düzeltme turu 1). Raf Sorgula `GET /api/bins/branches` kullanır.
- Ekranların otomatik testi yok; kabul tarayıcıda, rapordaki adımlarla yapılır (dev DB hazırlığı ve tohum çağrısı dahil).
- **Düzeltme turu 1** (`899c27e..`, "Issue 08 fix: …"; iki incelemenin önemli ve küçük bulguları, rapordaki "Fix round 1"):
  - Metin kilit dışında okunur; uzun önek dizisi doğrusal sürede okunur.
  - Stok katmanı kesimden önce uygulanır; sayfalama ilk 1000'e ulaşır (`SearchLayerResult.Kept`), metin grubu da 1000 (50 değil). 2000'den çok adayda `IStockAvailability.GetStockedAsync` kullanılır.
  - Tanım yenilemeleri biletli; dizin yeni sözlüğü yeniden hesaplamadan önce alır; sürüklenme denetimi tanımları tümüyle karşılaştırır.
  - Ölçü sorgusu kod olarak okunmaz; sondaki boşluk tamamlamayı kapatır (istemci dahil); tam kod alternatif koddan önce gelir; iki türlü okunan Belirsiz kart her katmanda "Olası".
  - Raf Sorgula eski yanıtı atar (`BinQuery`); `GET /api/stock/branches`; izinler istek başına bir kez okunur.
- Sonraki işlere devir notları issue 08'in 2026-12-08 notunda: 11, 13, 16b, 17.

## Task 11: Stok işlemleri ve basit ayırma

Brif: `.superpowers/sdd/execution-plan/task-11-brief.md` (Adım 0 dahil). Rapor: `.superpowers/sdd/execution-plan/task-11-report.md`. Commit'ler `fc3683b..`: önce Adım 0 (R2–R9), sonra "Issue 11 step 1–16".

### Denetleyici notları

- **Modül.** Inventory (`Operations/`: işleyici, uçlar, ayırma ve gerekçeler); sözleşmeler `OperationContracts.cs`. Catalog'a `IProductCatalog.GetUnitsAsync` ve `GetUnitNamesAsync` eklendi. Tek migration `AddReservationsAndReasons`: `Reservations`, `StockReasons` tabloları, `ReservationCodes` dizisi ve `StockMovements (PartyId, CreatedAt)` indeksi.
- **Adımlar.**
  1. Sözleşmeler, izin anahtarları ve saf kurallar (ayırma, işlem tablosu, gerekçeler, para birimi).
  2. Rolüne göre cari arama.
  3. Tablolar, `AYR-` dizisi, gerekçe tohumu, defterin müşteri indeksi.
  4. Gerekçe uçları ve 16 izin.
  5. İşlem yolu, Alış girişi ve Düzeltme girişi.
  6. Sat, Fire, İç kullanım; önerilen raflar, son satış fiyatı.
  7. Raf Taşı, Raf Düzelt, Muhafaza Değiştir, Hasarlıya al, Rafa geri al.
  8. Ayırma açma, ürün ekleme, liste, ayrıntı, özet (ADR 0009).
  9. Teslim, iptal ve rafa geri, süre uzatma.
  10. Rol tablosu, izin ve kanal 403'leri, anahtar tekrarı.
  11. Ekran istemcileri ve ortak bileşenler.
  12. Stok Giriş ve Stok Çıkış.
  13. Raf Taşı / Düzelt, Muhafaza Değiştir, Hasarlı / Bozuk, Gerekçeler.
  14. Ayrılanlar.
  15. Hızlı İşlem.
  16. Belgeler: ADR 0009, GLOSSARY "Gerekçe", "Ayırma Süresi" ve "Ayırma", issue notları.
  - Adım 15'ten sonraki bir commit, hiçbir cevap sözleşmesinin fiyat, maliyet ya da para birimi taşımadığını sınar.
- **Ekran istemcileri.** `IStockOperationsClient`, `IReservationsClient` ve `IPartiesClient.SearchAsync(q, role)`. `ApiResult` alan hatalarını (`Fields`) ve `available`'ı taşır.
- **Lokasyon.** İşlem ekranları `LocationPreference`'ı kullanır; yalnız İşlem erişimli lokasyonlar listelenir.
- **Test kapsamı.** Ekranların otomatik testi yok (16a kararı). Saf yardımcıların birim testi var (`IdempotencyKeyHolder`, `OperationTexts`, `BinInput`). Kabul tarayıcıda, rapordaki B-1…B-24 adımlarıyla yapılır.
- **Devir notları.** Issue 11'in 2026-12-08 notunda (T2), ayrıca 12, 13, 14, 15, 16 ve 17'nin notlarında. 08 ve 09 "kapandı".

## Task 12: Raf sayımı

Brif: `.superpowers/sdd/execution-plan/task-12-brief.md`, "Denetleyici kararı (2026-12-09)" dahil. Rapor: `.superpowers/sdd/execution-plan/task-12-report.md`. Commit'ler `a5581c9..`, "Issue 12 step 0–13" başlıklarıyla. Karar kaydı: ADR 0010.

### Denetleyici notları

- **S1 = a, ayar olarak.** Sayım sürerken rafa giriş de kilitlenir. Ayar `Inventory:CountLock:BlocksEntry`, varsayılanı `true`; kapatılırsa yalnız çıkış kilitlenir. Ayar `CountSummary.LocksEntry` ile ekrana gelir; başlatma sorusunun metni buna göre değişir.
- **Modül.** Inventory (`Counts/`: servis, uçlar, kurallar, fark, damga), sözleşmeler `CountContracts.cs`. Identity'ye `IUserDirectory.FindManyAsync` eklendi; bu yöntem mevcut `UserReference(Id, UserName, FullName)`'i döndürür. Tek migration `AddCounts`: `CountSessions`, `CountLines`, `CountResults` tabloları ve `CountCodes` dizisi.
- **Motor değişiklikleri.**
  - `PostingDocumentHeader` artık işlem içi bir adımdır ve reddedebilir (`WriteAsync`).
  - `CountLockPolicy.Check` giriş ve çıkışı aynı kuralla denetler; hareketin kendi sayım belgesi istisnadır.
  - `PostingContext.OwnCount` tanımlandı.
  - Belgeyle gelen sayım fazlası pasif kartta da yazılır.
  - `IPostingProbe` bir test dikişidir; üretimde boştur.
- **Adımlar.**
  0. M-5: seçilen kaynak raf aynı işlemde adla da geçiyorsa yeniden seçilir.
  1. Sözleşmeler, `CountRules`, fark hesabı, inceleme damgası.
  2. Kilit girişi de durdurur; kendi farkı kilitten geçer; işlem içi adım; `BinInfo.CountLocked`.
  3. Tablolar, dizi, gerekçe tohumu (kapsam bazında), `IUserDirectory`.
  4. Başlat, kör okumalar, sayılmamış raflar, özet.
  5. Satırlar (istemcinin ürettiği satır kimliği).
  6. Bitir, incele, onayla (aynı transaction), yeniden say, iptal.
  7. Sayım Farkları raporu; ayırma iptalinde önerilen dönüş rafı kilitli rafı atlar.
  8. İzin ve rol testleri.
  9. Eşzamanlılık turu (a)–(f), her biri 20 tur.
  10. Ekran istemcisi ve yardımcılar (`CountTexts`, `CountFlow`, `CountSheet`).
  11. Raf Sayımı ve sayma ekranı.
  12. Onay görünümü, Sayılmamış raflar, Sayım Farkları, menü.
  13. Belgeler.
- **Kilit sırası.** Önce raf (XLOCK), sonra sayım satırı. Onayda motor rafa S kilidi alır; kanca önce sayıma X, sonra rafa X alır. İki onayın çakışmasını motorun deadlock yeniden denemesi çözer; yarışı kaybeden onay sayımın yeni durumundan yanıtlanır.
- **Test kapsamı.** Ekranların otomatik testi yok (16a kararı). Saf yardımcıların birim testi var (`CountTextsTests`, `CountFlowTests`). Kabul tarayıcıda, rapordaki C-1…C-19 adımlarıyla yapılır.
- **Devir notları.** Issue 12'nin 2026-12-09 notunda (T2); ayrıca 13, 14, 15, 16 (16b dahil) ve 17'nin notlarında. 08, 09, 10 ve 11'e "12'de kapandı" notu eklendi.

## Task 13: Excel içe ve dışa aktarım

Brif: `.superpowers/sdd/execution-plan/task-13-brief.md`, "Denetleyici kararı (2026-12-09)" dahil. Rapor: `.superpowers/sdd/execution-plan/task-13-report.md`. Commit'ler `c9efe9a..`, "Issue 13 step 0–15" başlıklarıyla. Karar kaydı: ADR 0011.

### Denetleyici notları

- **S1 = b, S2 = b (sahibe sorulmadı).** Kip yükleme başına seçilir; varsayılan "Yalnız yeni kayıt ekle". Güncelleme yalnız dolu hücreleri yazar, hiçbir şeyi silmez; kilitli alan hatalı satırdır. Bilinmeyen marka yalnız "Onayla ve yaz" ile açılır; kategori, birim, lokasyon ve tedarikçi hiç açılmaz.
- **Motor.** `Otomasyon.Infrastructure/Excel`:
  - `ExcelSheetReader`: güvenli okuma, kıvrılmış başlık eşleme.
  - `ExcelBuilder`: şablon, hata raporu ve dışa aktarım dosyası.
  - `ImportEngine`: deneme, özet bağı, firma başına tek yazma, parça parça yazma.
  - `ExportEngine` ve `IExportSource`.

  Sözleşmeler `SharedKernel/Excel`'de (`ImportReport`, `ImportTexts`, `ExcelLimits`). ClosedXML 0.105.1; SixLabors.Fonts 1.0.1'e sabitlendi.
- **Adımlar.**
  0. ClosedXML ölçümü.
  1. Okuyucu.
  2. Dosya yazıcı.
  3. Motor.
  4. Uçlar.
  5. Raflar şablonu.
  6. Cariler ve kayış profilleri.
  7. `ProductWriter.CreateManyAsync` ve blok sayaç.
  8. Ürün kartları (8a), ana kodlar (8b), min/maks (8c).
  9. Sözlük, sınıf ilişkileri ve ana kod eşleri.
  10. Kart istisnaları ve eşdeğer grupları.
  11. Her liste için dışa aktarım.
  12. Ekranlar ve ölçüm: `/excel` (12a), "Excel'e aktar" düğmeleri (12b), `ExcelImportBenchmark` (12c).
  13. İzin ve rol testleri.
  14. Sağlamlık testleri.
  15. Belgeler.
- **Kurallar ekranlardan çıkarıldı.** Şablonlar ekranın kurallarını paylaşır:
  - `AffixWriter`,
  - `EquivalenceTableRules`,
  - `EquivalenceExceptionRules`,
  - dışa aktarım için ekranların `QueryAsync`/`*RowsAsync` sorguları.

  Uçlar bunları kullanacak şekilde değişti; davranış aynı kaldı.
- **Ölçüm.** Hepsi eşiğin altında:
  - 50.000 kartlık deneme 2,2 s, yazma 19,9 s, dışa aktarım 10,7 s.
  - 08 R1: 36 ms. 08 R3: kilit altında 3,2 ms.
  - 12'nin sınırları: Sayılmamış raflar 4–6 ms, inceleme 22–26 ms, 500 farkın onayı tek hareketle ~490 ms.
- **Test kapsamı.** Ekranların otomatik testi yok (16a kararı). `ImportTexts`'in birim testi var. Kabul tarayıcıda yapılır: brifteki C-1…C-14 adımları, rapordaki dev veritabanı hazırlığı ve `test-data/task-13/` örnek dosyalarıyla.
- **Devir notları.** 14, 15, 16 ve 17'nin 2026-12-09 notlarında. 06, 07, 08 ve 09'a "13'te kapandı" notu eklendi.

## Task 14: Açılış stoğu aktarımı

Brif: `.superpowers/sdd/execution-plan/task-14-brief.md`, "Denetleyici kararı (2026-12-15)" dahil. Rapor: `.superpowers/sdd/execution-plan/task-14-report.md`. Commit'ler `9336a3e..`, "Issue 14" başlıklarıyla. Karar kaydı: ADR 0012.

### Denetleyici notları

- **K1 = ret, düzeltme sayımla.** İkinci açılış reddedilir: aynı dosya "Aynı" olur, başka aktarımın açılışı olan kart ve raf çifti satır hatasıdır. Düzeltme Raf Sayımı ve Düzeltme girişi iledir; geri alma ekranı sonra, eklemeli. Eksik kart ve raf 14'te açılır (plan §8, issue 14, 13 brifi).
- **Adımlar.**
  1. `ExcelColumn.Aliases`: sahibin başlıkları için takma adlar; aynı alanı gösteren iki başlık reddedilir.
  2. `CardLookup` ürün şablonuyla ortak kullanılır.
  3. `IOpeningCards` (`Catalog.Contracts`): plan, aç, bitir.
  4. `OpeningStockRules`.
  5. Şablon ve deneme.
  6. Yazma: parça başına raflar, kartlar, tek hareket.
  7. İkinci yükleme koruması ve kaldığı yerden devam.
  8. İzin, deneme ve rol testleri.
  9. Excel ekranında "Açılış tarihi" alanı.
  10. `OpeningImportBenchmark` ve tarayıcı örnek dosyaları.
  11. Belgeler (ADR 0012, sözlük, issue notları).
- **Ölçüm.** 60.000 satır, 2 lokasyon, ~2.000 yeni raf, 120 parça; hepsi eşiğin altında:
  - A (50.000 yeni kart): temiz deneme 3,2 s, yazma 48,2 s, parça başına 0,40 s, tepe 536 MB, ikinci yükleme 1,1 s + 1,1 s.
  - B (50.000 var olan kart): temiz deneme 3,9 s, yazma 29,5 s, parça başına 0,25 s, tepe 667 MB, ikinci yükleme 1,0 s + 1,1 s.
- **Test kapsamı.** Ekranın otomatik testi yok (16a kararı). Kabul tarayıcıda yapılır: brifteki D-1…D-11 adımları, rapordaki dev veritabanı hazırlığı ve `test-data/task-14/` örnek dosyalarıyla.
- **Devir notları.** 15, 16, 17 ve 18'in 2026-12-15 notlarında. 10 ve 13'e "14'te kapandı" notu eklendi.

## Task 15: Hareket geçmişi ve stok durumu

Brif: `.superpowers/sdd/execution-plan/task-15-brief.md`, "Denetleyici kararı (2026-12-16)" dahil. Rapor: `.superpowers/sdd/execution-plan/task-15-report.md`. Karar kaydı: ADR 0013. Durum: yapıldı (tarayıcı kabulü E-1…E-13 denetleyicide).

### Denetleyici notları

- **Commit'ler** (taban `cba49dd`, "Issue 15" başlıklarıyla):
  - `49dec1d` Reporting module skeleton
  - `66ff9dc` reporting views and the movement user index
  - `0ae7485` Hareket Geçmişi list
  - `442b2bc` Ayrıntılı Liste and movement detail
  - `ae62ca7` Stok Durumu and Raf İçeriği
  - `8c0a87c` reverse a movement
  - `e51fdbc` report exports and permission tests
  - `2d205a7` Hareket Geçmişi screen
  - `1828923` Stok Durumu and Raf İçeriği screens
  - `65f15a0` reports benchmark
  - `983d40e` refuse an over-cap report export at once (benchmark: 46.6 s to 0.2 s)
  - `ed83ef1` keep the Liste/Ayrıntılı choice out of the report addresses
  - Belge commit'i sonra gelir.
- **Kapsam.** Reporting modülü gerçek modül oldu (`ReportingDbContext`, `reporting` view'leri); Hareket Geçmişi (Liste ve Ayrıntılı Liste, ayrıntı, Geri al), Stok Durumu, Raf İçeriği ve beş Excel kaynağı. Dört yeni izin: `Inventory.Movements.View/Export/Reverse`, `Inventory.Stock.Export`. Göç: Reporting `AddReportingViews`, Inventory `AddMovementUserIndex`.
- **Test.** Taban 2416 toplam / 2405 geçer / 11 skipped; şimdi 2486 / 2474 / 12 skipped (yeni açık `ReportsBenchmark`), 0 başarısız, sıfır uyarı.
- **Ölçüm** (`ReportsBenchmark`, LocalDB, HTTP, 10 tekrarın medyanı; 50.001 kart, 152.303 pozitif + 60.000 sıfır bakiye, 282.200 hareket, 663.999 defter satırı, RCSI açık; hepsi eşiğin altında):
  - Hareket Liste ilk sayfa 10,1 ms, Ayrıntılı 10,6 ms; süzgeçler 7–43 ms; derin sayfa 17,3 ms; 500 kalemlik ayrıntı 12,9 ms.
  - Stok Durumu Liste ilk sayfa 224,6 ms (≤ 500), Ayrıntılı 228,4 ms (≤ 300); Raf İçeriği tek raf 9,3 ms.
  - 16 eşzamanlı yazma sürerken Liste 15,2 ms; Geri al tek hareket 38,5 ms, 500 satırlık açılış parçası 182,9 ms.
  - Excel: Hareket Ayrıntılı 96.341 satır 14,4 s (+248 MB); Stok Durumu Liste 50.002 satır 10,7 s; Stok Ayrıntılı bir lokasyon 76.321 satır 22,3 s; iki lokasyon 400 ile 0,2 s (983d40e'den önce 46,6 s).
  - `StockBalances` toplamı = `StockQuants` pozitif toplamı (754.455). İlk ölçümde koşullu indeks gerekmedi sanıldı; düzeltme turunda kısıtlı kullanıcı ölçülünce gerekti (`StockMovements.BranchId` + `IX_StockMovements_BranchId_CreatedAt`); sıfır satır temizliği yapılmadı. Güncel tablo ADR 0013'te.
- **Sapmalar.**
  - `MovementTexts` `Inventory.Contracts`'ta (sunucu metni yazar); Web.Ui'de ekrana özel `ReportTexts`. Tür adları motorun var olan adlarıdır; `MovementRules.KindName` `MovementTexts`'e yönlenir.
  - K3: satır iki yanda tek lokasyon kodu gösterir (T2 transferi taraf başına lokasyon ister).
  - `raf-icerigi` dışa aktarımı `branchId` olmadan görünen bütün lokasyonları Lokasyon sütunuyla yazar; ekran ucu lokasyonu zorunlu kılar.
  - Dışa aktarım bütün sayfaları tek SNAPSHOT işleminde okur (düzeltme turu; ilk sürüm OFFSET ile canlı veriyi okuyordu); ilk sayfadan önce sayım yapıp sınırı aşanı hemen reddeder.
  - Eklenenler: `GET /api/reports/branches`, `MovementDetail.CanReverse`, `MovementLineRow.UnitCost` ve `Condition`, `BinContentsReportRow.BranchId/BranchCode`.
  - Hareket ayrıntısı iletişim kutusudur (çekmece değil); Cari süzgeci pasif cariler dahil hepsini kabul eder; `Reversal` gerekçeleri tohumun son kapsamıdır; Liste/Ayrıntılı seçimi adreste değildir.
- **Test kapsamı.** Ekranların otomatik testi yok (16a kararı); kabul tarayıcıda: brifteki E-1…E-13 adımları. E-10'dan sonrası dev veritabanına yazar; iş sonunda yedek geri yüklenir.
- **Devir notları.**
  - Issue 16, 17 ve 18'in 2026-12-16 notlarında; 10, 11, 12, 13 ve 14'e "15'te kapandı" notu eklendi.
  - **T2** (ayrı issue dosyası yok, burada ve issue 15 notunda):
    - Transfer iki lokasyona dokunduğunda K1 ve K3 genişler: bugün bir satır iki yanda aynı lokasyon kodunu gösterir; hareketin lokasyonu iki taraflı görünürlük olmalıdır.
    - Satış raporları (Müşteri × Ürün, Ürün × Müşteri, Eşdeğer Grup Satışı) `reporting.MovementLines` üzerine, `Sale` + `Deliver` ve ters hareket işaretli karşıt olarak, `PartyId` ile kurulur.
    - Stok Durumu'na Kontrolde ve Tedarikte kolonları eklenir (Gidecekler ve Yoldaki kolonları var, T1'de boş).
- **Sahibe düşen.** Yok; önerilir: Roller'de yeni dört izni gözden geçirmek, canlıda `Cost.View` verilecek kişiyi belirlemek.
- **İnceleme ve kabul (2026-12-16).**
  - İki inceleme (motor, platform): 0 Critical, toplam 4 Important; düzeltme turu `702946a..e90b100` (11 commit): SNAPSHOT dışa aktarım, `StockMovements.BranchId` ve indeksi, sayılan rafta 409, sayım farkının geri alınması testi, izinli bağlantılar, "Tam kod" + Marka.
  - Yeniden inceleme: READY. Son düzeltmeler `b2223fe..25792e6` (4 commit): Muhafaza sütununda "Belirtilmemiş", geri alma kutusunda not sınırı, canlıya geçiş notları (issue 18).
  - Tarayıcı kabulü E-1…E-13 geçti (yönetici ve deneme Satış Personeli, masaüstü ve 375 px); sayılan rafa geri alma yalnız uç testinde. Dev veritabanı yedekten geri yüklendi.
  - Denetleyici tam koşusu: 2506 toplam / 2494 geçer / 12 skipped / 0 başarısız.

## Task 16b: Ana sayfa, favoriler, Tara ve PWA

Brif: `.superpowers/sdd/execution-plan/task-16b-brief.md`. Rapor: `.superpowers/sdd/execution-plan/task-16b-report.md` ("Düzeltme turu" ve "Son düzeltmeler" dahil). İncelemeler: `review-16b-engine.md`, `review-16b-platform.md`, `review-16b-fixround.md`. Durum: yapıldı (tarayıcı kabulü denetleyicide); **sahibin iPhone kamera denemesi bekliyor**. Karar kaydı: yeni ADR yok.

### Denetleyici notları

- **Commit'ler** (taban `fbd8e8f`, "Issue 16b" başlıklarıyla; 26 commit):
  - Uygulama `73c26a6..8d26692` (11): `73c26a6` one screen catalog for the menu and the home tiles; `9bd7d64` user favorites (identity.UserFavorites); `ad1036b` favorites client and state; `ea4ac3c` Bekleyen İşler service; `727a2db` home page tiles, favorites and pending work; `e06b2f2` top bar (search, location, bell, device); `9a8c608` mobile bottom bar and Görevler; `036574d` Tara (zxing-wasm camera scan); `59f90de` camera buttons on the shelf and product boxes; `3f7bda1` shared Liste / Ayrıntılı Liste switch; `8d26692` PWA manifest, icons and service worker.
  - Düzeltme turu `e017795..cebfe48` (7): alt çubuk ve FAB/`.count-bar` boşluğu, zxing-cpp lisansı, favori sınırı yarışı, çıkıştan sonra önceki kullanıcının durumu, her kaynağın izninin sabitlenmesi, üst aramada etiket reddi ve klavye, kameranın başlatma/durdurma/kayıp yarışları, iki sekmede güncelleme ve PWA testleri.
  - Son düzeltmeler `048757b..d1e9604` (7) ve `3b76fe1`: `app.css` MudBlazor'dan sonra yüklenir, tek başlatma ve çıkışı geçen başlatmanın etkisizliği, etiketin Ürün Ara üzerinden Raf Sorgula'ya gitmemesi, sayımların iki kez sayılmaması, üst çubuk/kutucuk düzeni, görünmeyen favorilerin Kaldır ile silinmesi ve yıldız adları, metin sabitleyen testlerin sınırının yazılması; `3b76fe1` seçili Liste modunun görünmesi ve geliştirme servis işçisinin Yenile'yi yanıtlaması.
  - Belge commit'i sonra gelir.
- **Kapsam.** Ekran kataloğu (`ScreenCatalog`, altı grup; menü, kutucuk, arama ve favori çözümü tek kaynak); favoriler (`identity.UserFavorites`, `GET/PUT/DELETE /api/me/favorites`, tür başına 24, görünmeyen favori için Kaldır); `PendingWork` (altı kaynak, çakışmasız rozet toplamı, `/gorevler`); üst çubuk (genel arama + `SearchRoute`, lokasyon seçici, zil, cihaz satırı); telefon alt çubuğu (Ara/Tara/Görevler/Menü); Tara (`ScanDialog`, `ScanReading`, `ScanTexts`, zxing-wasm 3.1.9 yerel) ve formlarda kamera düğmeleri; `ListModeSwitch`; PWA (gerçek ama geçici "OT" ikonlar, maskable, ana ekran meta'ları, servis işçisinde `/api` muafiyeti, yeni sürüm şeridi). Göç: Identity `AddUserFavorites` (yalnız `identity.UserFavorites`). Mimari testler değişmedi (yeni proje türü yok).
- **Test.** Taban 2506 / 2494 / 12 / 0 → uygulama 2675 / 2663 / 12 / 0 → düzeltme turu 2739 / 2727 / 12 / 0 → son düzeltmeler 2749 / 2737 / 12 / 0 → `3b76fe1` ile **2750 / 2738 / 12 / 0** (toplam / geçer / skipped / başarısız; NU1902/NU1903 dışında uyarı yok). Yeni sınıflar: `ScreenCatalogTests`, `UserFavoritesTests`, `FavoriteListsTests`, `FavoritesStateTests`, `PendingWorkTests`, `SearchRouteTests`, `ScanReadingTests`, `ScanTextsTests`, `ScanScriptTests`, `PwaManifestTests`, `PwaServingTests`, `BottomSpaceTests`, `StylesheetOrderTests`, `ShellLocationTests`. Bir tam çalıştırmada `ReservationStorageTests.A_reservations_reads_use_the_document_index_of_the_balances` bir kez kırmızı oldu; test `sys.dm_db_index_usage_stats` sayacına bakıyor, paralel yükte oynayabilir, tek başına ve sonraki çalıştırmalarda yeşil (dokunulmadı).
- **Sapmalar** (rapor: 19 madde; öne çıkanlar).
  - K1 f telefon testi "yalnız Ürün Ara" değil, kodun gerçeğini sabitler: Catalog.Products.View katalog tanım ekranlarını da açar.
  - `LocationPreference.Changed` adım 4'te geldi; `ApiResult.Forbidden` ve gövdesiz `ApiHttp.SendAsync` eklendi.
  - Ayrılanlar ve Raf Sayımı seçilen sekmeyi adrese yazar (`?durum=`, `?sekme=`); gezintide Bekleyen İşler yalnız son okuma 60 saniyeden eskiyse yenilenir.
  - Üst çubuk kamera düğmesi yalnız geniş görünümde (telefonda Tara alt çubukta); alt çubuk "Ara" izinsiz kullanıcıda üst çubuk aramasını açar.
  - Yeni sürüm şeridi MudBlazor snackbar değil `js/pwa.js`'in DOM şeridi; `theme_color` `#594ae2`.
  - Vendor dosyaları için `.gitattributes`; zxing-cpp Apache-2.0 dosyasını denetleyici ekledi (npm paketinde yok). "Raf içeriği raporu" bağlantısı Raf Sorgula sonucuna eklendi.
  - Düzeltmelerle: görünmeyen favoriler 24 sınırına sayılır ve Kaldır ile silinir; rozet her sayımı bir kez sayar ("24 saati geçen" satırı rozete girmez); `app.css` MudBlazor'dan sonra yüklenir.
- **Atlananlar (kasıtlı).** `capture="environment"` kalıyor (iPhone denemesinden sonra karar); kareyi küçültmek telefonla denenmeden yapılmadı; ↓/↑ ile imlecin de taşınması (Blazor'da tuşa göre `preventDefault` yok) ekran okuyucuyla bakılacak; ilk GET dönmeden basılan yıldızın görünüşte kaybolması (veri kaybı yok).
- **Test kapsamı.** Ekranların otomatik testi yok (16a kararı). **Tarayıcı kabulü F-1…F-14 denetleyicide yapıldı** (yönetici ve deneme Satış Personeli; 1366, 800 ve 375 px); dev veritabanı yedekten geri yüklendi. **Gerçek kamera taraması yalnız sahibin iPhone'unda denenebilir** (bekliyor).
- **Devir notları.**
  - **17:** `PendingWork.RefreshAsync()` ve `Changed`, `LocationPreference.Changed` (issue 17 notu).
  - **18:** canlıda PWA ve HTTPS kabulü, manifest `id` değişmez, servis işçisi güncelleme akışı, Caddy önbelleği ve `_framework` 500 riski, `Cache-Control`, iPhone ana ekran uygulaması ayrı cihaz, zxing dosyaları `wwwroot/lib` altında, **NU1902/NU1903 paket uyarıları** (`Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `Microsoft.Extensions.Identity.Core`, `Microsoft.Extensions.Validation` 10.0.15) canlıdan önce güncellenir (issue 18 notu).
  - **T2:** yeni belge ekranları `ScreenCatalog`'a girer (rota ve yetki testleri zorlar); Bekleyen İşler kaynak kaydına raflanacak/toplanacak/gelecek transfer/rafa geri alınacak/mal kabul/uyuşmazlık kalemleri; belge Liste/Ayrıntılı çiftleri `ListModeSwitch` ile; masaüstü uygulaması `IBarcodeScanner` uyarlamasını yazar.
  - **15:** menü yeniden düzenlendi, yerel Liste/Ayrıntılı anahtarı ortak bileşene çıktı, Favori Raporlar rotaları katalogda (issue 15 notu).
- **Sahibe düşen.**
  1. **iPhone'da HTTPS kamera denemesi (bekliyor; issue 16 kabulü açık):** geçici tünel `https://localhost:7218`'e bağlanır; giriş (işyeri ağı bayraklı olmayan kullanıcıyla), `/cihazlar`'dan cihaz onayı ve Telefon türü; Tara ile raf QR'ı (Raf Sorgula açılmalı), ürün barkodu ve iç kod (Ürün Ara ayrıntısı açılmalı); karanlıkta zorlanma not edilir.
  2. İsteğe bağlı: ana ekrana ekleme (ayrı cihaz, onay gerekir; Tara orada da denenir).
  3. Logo gelince `wwwroot` altındaki beş geçici PNG ikon değiştirilir.
  4. Canlıdan önce üç paket uyarısı güncellenir (issue 18).
- **İnceleme ve kabul (2026-12-17).**
  - İki inceleme (motor: 0 Critical / 0 Important / 4 Minor / 6 Nit, READY; platform: 0 / 4 / 9 / 6, NEEDS FIXES: alt çubuğun FAB, `.count-bar` ve çekmecenin üstünde kalması ve eksik zxing-cpp lisansı). Düzeltme turu `e017795..cebfe48` (7 commit).
  - Tarayıcı kabulü (yönetici ve deneme Satış Personeli; 1366/800/375 px) geçti; çıkan bulgular B-1…B-8: Raflar FAB'ı (app.css sırası), Liste/Ayrıntılı seçili görünmüyor, girişte tekrarlı istekler, favori kutucuğunda kelime bölünmesi, üst çubukta sıkışan arama, rozetin sayımı iki kez sayması, adsız yıldızlar, silinemeyen görünmeyen favoriler. Geçenler: kutucuklar = menü (36), favoriler kalıcı ve kullanıcıya özel, 24 sınırı, Bekleyen İşler satırları/yetkileri/lokasyon, `?sekme=onay`, arama (ekran, etiket, iç kod, klavye), zil, cihaz satırı, Tara elle yazma (bozuk etiket, bilinmeyen, barkod), tarayıcıda zxing EAN-13 çözümü, 375 px alt çubuk/çekmece/sayım çubuğu, telefon kanalında Stock.View kutucuklarının gizlenmesi, etiket reddi, Liste/Ayrıntılı (18 kalem, adres değişmez), manifest/ikonlar/meta, `/api/nope` 404.
  - Yeniden inceleme (`review-16b-fixround.md`): NEEDS FIXES, 0 Critical / 1 Important / 4 Minor / 5 Nit (I-1 = B-1; M-1, M-2 aynı kök neden; M-3 etiketin Ürün Ara yolu; M-4 çıkışı geçen başlatma). Son düzeltmeler `048757b..d1e9604` (7 commit) ve tarayıcıda yeniden denetim: B-1, B-3, B-4, B-5, B-6, B-7, B-8 ve M-1 geçti; kalan iki bulgu (Liste/Ayrıntılı seçimi hâlâ şeffaf; geliştirme servis işçisi `skipWaiting`'i yanıtlamıyor, şerit takılı) `3b76fe1` ile giderildi.
  - **Yalnız testle kapsananlar:** yayımlanmış servis işçisi ve iki sekmeli güncelleme (tarayıcıda yayımlanmış derleme denenmedi; `PwaManifestTests`, `PwaServingTests`). **Gerçek kamera:** sahipte. Dev veritabanı yedekten geri yüklendi.

## Task 17: SignalR ile anlık güncelleme

Brif: `.superpowers/sdd/execution-plan/task-17-brief.md`. Rapor: `.superpowers/sdd/execution-plan/task-17-report.md` ("Düzeltme turu" ve "Son düzeltmeler" dahil). İncelemeler: `review-17-engine.md`, `review-17-platform.md`, `review-17-fixround.md`. Durum: yapıldı (tarayıcı kabulü denetleyicide); **sahibin iPhone iki cihaz denemesi bekliyor**. Karar kaydı: ADR 0014 (`docs/adr/0014-canli-guncelleme-ince-sinyal.md`).

### Denetleyici notları

- **Kesinti.** Uygulayıcı haftalık kullanım sınırına takıldı (2026-12-17, 6. adımdan sonra: `2b95bfa..5b6a027` işlenmişti, ağaç temizdi) ve 2026-12-21'de 7. adım ve rapor için kaldığı yerden sürdü.
- **Commit'ler** (taban `b61c110`, "Issue 17" başlıklarıyla; 15 commit; düzeltme turundan itibaren commit iletilerinde ortak yazar satırı yok):
  - Uygulama `2b95bfa..54baf98` (7): `2b95bfa` live signal contract and the coalescer; `9373801` Identity answers what a live connection may see; `ea42be4` the live hub, its audience and access checks; `45400fd` modules publish live signals; `a2d3b01` LiveUpdates, LiveRefresher and PendingLive in Web.Ui; `5b6a027` SignalR transport for the browser; `54baf98` open screens refresh themselves.
  - Düzeltme turu `54baf98..951a8d4` (5): `38a30bf` Geri al altında `Reservations`; `5450df8` yayıncı sağlamlaştırma (erişim dönemi, gönderim zaman aşımı, kuyruk dolması testi, ayar canlı okunur); `c14e755` yeniden bağlanmadan sonra tazeleme ve kesinti simgesi adı; `bd66ba7` sessiz yeniden okumalar kullanıcının istediğini bozmaz (`LiveListReload`); `951a8d4` SignalR sınır testi her yolu görür.
  - Son düzeltmeler `951a8d4..000559d` (3): `d56c817` canlı ayarlar açılışta denetlenir, sessiz kesintiler; `34c9fc6` yeniden denemeyle gelen ilk bağlantı tazeler, kesinti simgesi tek ad; `000559d` ekranlar kendi okumalarını bekler ve temiz ayrılır.
  - Belge commit'i sonra gelir.
- **Kapsam.** `/api/live` SignalR hub'ı (host'ta; WebSocket ve long-polling, SSE kapalı); SharedKernel `Live/` (`LiveTopic`, `LiveSignal`, `LivePace`, `ILiveSignals`, `NullLiveSignals`, `LiveWire`, `LiveJsonContext`); host'ta `LiveBroadcaster`, `LiveCoalescer`, `LiveAudience`, `LiveConnections`; Identity `ILiveAccess` (`LiveAccessReader`); modül yayınları (Inventory `StockLiveHandler` ve uç noktası süzgeci, Counts, Identity cihaz/erişim, Catalog `LiveCatalogSubscriber`); Web.Ui `ILiveTransport`, `LiveUpdates`, `LiveRefresher`, `PendingLive`, `LiveStatus`, `LiveStaleBar`, `LiveMatch`, `LiveTexts`, `LiveListReload`; Web.Client `SignalRLiveTransport` ve `wwwroot/js/live.js`; 14 ekranın ve bir diyaloğun aboneliği; `Live` ayarları. Paket: `Microsoft.AspNetCore.SignalR.Client` 10.0.16. **Göç yok.** Mimari testler: yeni `SignalrBoundaryTests` (SignalR yalnız host `Live/` ve Web.Client'ta).
- **Test.** Taban 2750 / 2738 / 12 / 0 → uygulama 2858 / 2846 / 12 / 0 → düzeltme turu 2873 / 2861 / 12 / 0 → son düzeltmeler **2883 / 2871 / 12 / 0** (toplam / geçer / skipped / başarısız; her çalıştırmada sıfır uyarı). Yeni sınıflar arasında: `LiveWireTests`, `LiveCoalescerTests`, `LiveAudienceTests`, `LiveHubAuthorizationTests`, `LiveStockSignalTests`, `LiveWorkSignalTests`, `LiveBroadcasterTests`, `LiveConnectionLifetimeTests`, `LiveOptionsTests`, `LiveUpdatesTests`, `LiveRefresherTests`, `PendingLiveTests`, `LiveMatchTests`, `BinQueryLiveTests`, `SignalrBoundaryTests`. Adım 4'te `ProductTests.A_card_under_a_base_code_takes_its_category_and_cannot_name_another` bir tam çalıştırmada bir kez kırmızı oldu (`CatalogTestData.NewPrefix` rastgele önek çakışması olası; canlı güncellemeyle ilgisiz; tekrarda ve sonraki çalıştırmalarda yeşil; dokunulmadı).
- **Sapmalar** (rapor sapma listesi; öne çıkanlar).
  - `LiveSignal.Touches` üç yüklemesi `Guid`'de ayırt edilemediği için `TouchesProduct/TouchesBin/TouchesBranch` oldu; `LiveJsonContext` 1. adıma, SignalR istemci paketi 3. adıma çekildi (testler istedi); Identity uygulaması `LiveAccessReader` (kayıt `LiveAccess` adını taşıyor); `LiveWireTests` SharedKernel.Tests'te.
  - Test altyapısı: `DeviceFlowApiFactory` mühürsüz, `BrowserClient` işleyicilerle (`Http`, `CookieHeader`), `StockWorld.CreateAsync` yönetici `HttpClient` aşırı yüklemesi, `ManualTimeProvider`, `FakeLiveTransport`. Erişim sinyali isteyen hub testleri 4. adıma kaydı.
  - `Live:MaxConnectionHours` `double`; hub `HttpContext`'i uzun yoklamada çerez okunsun diye hub bağlamından kurar (WebSocket'te kendi bağlamına dokunmaz); yayıncı en az saniyede bir uyanır; negotiate için ayrı ara katman yok (SignalR zaten `no-cache, no-store` verir, testle doğrulandı).
  - Toplu kart yazımları (`ProductWriter.BulkFinishedAsync`) kendi `Wide` `Catalog` sinyalini yollar (besleyici kart kart çağrılmaz; ikinci dizin yenilemesi önlendi), yan etki olarak açılış aktarımı da bir `Catalog` sinyali yollar. Ayırma ve sayım sinyalleri lokasyon taşımaz. Yeni "onay bekliyor" cihaz sinyali yalnız gerçek değişimde. Birleşen sinyalde boş `BranchIds` "her lokasyon" demektir; farklı belgeler `null` olur.
  - Tarayıcı aktarımı `WithAutomaticReconnect` yerine kendi döngüsüyle (aynı takvim): ön plana dönüş beklemeyi kısaltabilsin, 30 sn'den uzun gizli kalan bağlantı baştan kurulsun. `Resumed` ve yeniden bağlanma tazelemesi birleşir (`LiveUpdates.MergeWindow` 2 sn, ekran başına 300 ms sessizlik).
  - Liste kuralı: ilk sayfada sessiz yeniden okuma, "Daha fazla" sonrası "Liste değişti · Yenile" şeridi (Ayrılanlar dahil). Yeni `LiveMatch`, `BinQuery.ReloadAsync`; Hızlı İşlem seçili satır notu (`LiveTexts.RowChanged`). Sinyal fırlatan test yayıncısı yalnız `Stock` için fırlatır (girişin kendisi artık `Devices` yayınlar).
  - Düzeltme ve son düzeltme turlarında eklenenler: `Live:SendTimeoutSeconds` ve `Live:QueueCapacity` ayarları ve açılış denetimi (`LiveOptions.Problems`, `ValidateOnStart`); erişim dönemi (`Epoch`: bağlanırken iptal edilen cihaz bir sonraki turda yakalanır); başarısız görüntü okumasında fail-closed ama saniyede bir değil süpürmede yeniden deneme; `LiveCoalescer` ayarı her kullanımda okur; `LiveListReload`; `SignalrBoundaryTests` `.cs/.razor/.csproj/.props/.targets` ve `FrameworkReference`/Web SDK taraması.
- **Atlananlar ve devirler (kasıtlı).** Bildirim saklama ve okundu **T2**. Favoriler canlı değil. `LocationPreference.Changed` bağlanmadı. **Platform M-6 (masaüstü iş parçacığı):** `LiveRefresher` ilgi süzgecini sinyali yükselten iş parçacığında çalıştırır, `PendingLive` zamanlayıcı geri çağrısından `RefreshAsync` çağırır; tek iş parçacıklı WASM'de zararsız, masaüstü (WPF BlazorWebView) uyarlaması olayları arayüz iş parçacığına aktarmalı ya da `LiveRefresher` bir dağıtıcı (`Func<Func<Task>, Task>`) almalı; `ILiveTransport` belgesinde yazılı. **Platform M-8 (aktarım testleri):** hiçbir test projesi `Otomasyon.Web.Client`'a başvurmaz; yeniden bağlanma takvimi ve görünürlük kararı birim testsiz (tarayıcı kabulü kapsar); ileride karar mantığı Web.Ui'de saf bir sınıfa çıkarılabilir. **Not (2027-01-02):** taşıma `Web.Http`'dedir (ADR 0034) ve yeniden bağlanma takvimi testlidir (`SignalRLiveTransportTests`, `BrowserLiveTransportTests`).
- **Test kapsamı.** Ekranların otomatik testi yok (bUnit yok, 16a kararı); mantıkları saf ve testli parçalarda: `LiveRefresher`, `LiveUpdates`, `LiveMatch`, `LiveTexts`, `LiveListReload`, `BinQuery.ReloadAsync`, `SearchLayerView.Touched`, `PendingLive` ve `ShellLocation` bağlantısı. Sunucu tarafı tam entegrasyon testlidir (yetki, alıcı seçimi, kesme, birleştirme, yavaş alıcı, kuyruk dolması). Her kırmızı-yeşil adımda test önce beklenen nedenle kırıldı; hemen geçen testler kasıtlı bozmayla (sabotaj) kırılabildiği kanıtlandı.
- **Devir notları.**
  - **18:** WebSocket yükseltmesi ve `Host` başlığı, tamponlama (`flush_interval -1`, `encode` dışı), zaman aşımları, tek sunucu (backplane/sticky yok), `Cache-Control`, **`Origin` varsayılan denetlenmez (koruma `SameSite=Strict`; alan adı belli olunca `AllowedOrigins`)**, kırpılmış yayının çalışma zamanı (F-12) iki cihazla bir kez, iPhone ana ekran uygulamasında arka plandan dönüş, üretim `Live` ayarları, canlıda F-1/F-3/F-7/F-10 (issue 18 notu).
  - **T2:** yeni belgeler `LiveTopic`'e yeni numara ekler (numaralar hiç yeniden numaralanmaz); `PendingLive`'a kaynak; belge ekranları `LiveRefresher`; bildirim saklama/okundu (kişi mi cihaz mı, veri biçimini belirler: o zaman sahibe sorulur). Plan T2 maddesine not eklendi.
  - **Masaüstü uygulaması:** `ILiveTransport` uyarlaması (aynı hub; token ile gelen kimlik için `ILiveAccess.IdentifyAsync` token'dan okur; olayları arayüz iş parçacığına aktarır).
  - **10–16b devir satırları** (issue 10, 11, 12, 13, 14, 15, 16b notlarındaki 17 devirleri) her birine "2026-12-21 — 17'de bağlandı" notu olarak yazıldı (16b için ayrıca T2'ye ertelenenler).
- **Sahibe düşen.**
  1. **iPhone'da iki cihaz denemesi (kabul ölçütünün elle kısmı, bekliyor):** bilgisayarda ve iPhone'da (geçici HTTPS tüneliyle) aynı ürün açıkken birinde stok çıkışı yapılır, öteki sayfa yenilenmeden değişmeli. **Tünel WebSocket geçirmeli olmalı** (ngrok ve Cloudflare tüneli geçirir, bazıları geçirmez; geçirmezse long-polling'e düşer, çalışır ama gecikir; gecikme not edilir).
  2. iPhone ana ekran uygulaması ayrı cihazdır (ADR 0004): arka plana alıp dönünce tek tazeleme olmalı.
  3. Sonuç (çalıştı/çalışmadı, hangi ekranlar yenilenmedi) denetleyiciye bildirilir. Başka eylem yok: göç, yeni ayar seçimi ya da paket kararı yok.
- **İnceleme ve kabul (2026-12-21).**
  - İki inceleme: motor APPROVE (0 Critical; I-1 Geri al altında ayırma sinyali eksik; M-1…M-6), platform NEEDS FIXES (0 Critical; Important I-1…I-4: sessiz yeniden okuma "Daha fazla" ile yarışıyor, yenileyici ilk beklemeden önce kurulmayınca abonelik sızıyor, Ürün Ara katmanları çöküyor, `Resumed` yeniden bağlanmadan önce geliyor; M-1…M-9). Düzeltme turu `54baf98..951a8d4` (5 commit); yeniden inceleme (`review-17-fixround.md`) APPROVE; çıkan N-1…N-9 ve tarayıcı bulgusu B-1 son düzeltmelerle (`951a8d4..000559d`, 3 commit) giderildi.
  - **Tarayıcı kabulü** (iki cihaz = uygulama paneli ve Playwright, ikisi yönetici; dev veritabanı yedekten geri yüklendi): **geçti** F-1 (bağlantı), **F-3 (kabul ölçütü: 7→6, yüklenme ışığı yok, tek okuma)**, F-4 (Hızlı İşlem, girdi korunur), F-5 (sayım Görevler'de canlı), F-6 (onay bekleyen cihaz), F-8 (iptal aynı saniyede keser, giriş sayfasına düşer), F-10 (sunucu durdur-başlat: gösterge, tek tazeleme, girdi korunur). **Tarayıcıda denenmeyenler:** F-7 (başka kullanıcı izinleri; entegrasyon testleri kapsar), F-9 (toplu aktarım), "Liste değişti" şeridi (dev veride ikinci sayfa yok), 30 sn gizli kalma ve 375 px; **F-12 (kırpılmış yayının çalışma zamanı) 18'e bırakıldı** (yayın uyarısız derlendi).
  - Küçük bulgu (B-1: kesinti simgesinde iç içe iki `img` rolü) `34c9fc6` ile düzeltildi; tarayıcıda yeniden bakılacak noktası erişilebilirlik ağacında tek `img`.
