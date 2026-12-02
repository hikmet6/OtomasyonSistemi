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
