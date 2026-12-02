# 04 – Lokasyon ve cari

Status: needs-triage
Blocked by: 02

## Kapsam

- Organization: Firma (her kayıtta CompanyId) ve Lokasyon (Mağaza/Depo tipi, izinli IP listesi, Ayrılanlar alanı açık mı).
- Lokasyon açılınca Inventory modülü o lokasyonun özel alanlarını (Gelenler, Gidecekler, Ayrılanlar, Hasarlı, Yoldaki) bir entegrasyon olayıyla oluşturur.
- Parties: minimal Cari kartı (kod, unvan, tür, VKN/TCKN, vergi dairesi, telefon, e-posta, adres, müşteri/tedarikçi işaretleri, aktif).
- Yazdıkça cari arama ucu; Cari Kartlar ekranı.
- 02'den devralınan: kullanıcı × lokasyon erişimi (Görüntüle / İşlem). Kayıt Identity modülünde (`UserBranchAccess`), lokasyon kimlikleri Organization.Contracts üzerinden doğrulanır; diğer modüller erişimi Identity.Contracts'taki bir arayüzle sorar (ör. `IBranchAccess.CanOperateAsync(userId, branchId)`).

## Kabul ölçütleri

- Mağaza ve Depo 1 tanımlanabilir; ikisinde de özel alanlar otomatik bulunur.
- Yönetici bir kullanıcıya lokasyon bazında Görüntüle ya da İşlem erişimi verebilir; olmayan bir lokasyon kimliği reddedilir.
- Cari araması 3 harften sonra 300 ms altında öneri döner.
- VKN 10, TCKN 11 hane olarak doğrulanır.

## Bağlam

GLOSSARY: Lokasyon, Alan, Cari

## Comments

**2026-12-01 — uygulandı (API + Lokasyonlar, Cari Kartlar ekranları + Kullanıcılar/Cihazlar eklemeleri).** Organization (`org`): tek `Company` kaydı açılışta oluşur (`Organization:CompanyName`, yoksa "Firma"); `Branch` ve `Party` her kayıtta `CompanyId` taşır. Lokasyon kodu büyük harfe invariant culture ile çevrilir (A-Z, rakam, tire; en çok 20; değişmez), IP aralıkları CIDR ya da tek adres olarak doğrulanıp kanonik yazılır (`192.168.1.5/24` gibi host bitli yazım reddedilir; IPv4-mapped IPv6 adresler IPv4 sayılır). Diğer modüller `Organization.Contracts` içindeki `IBranchDirectory` (liste, bul, var mı, `IsInAnyAllowedNetworkAsync`) ve `ICompanyDirectory` ile okur; IP eşleştirme Organization'da kalır, Identity aralıkları ayrıştırmaz. Lokasyon pasife alma/silme yok (kapsamda değildi). Parties (`parties`): kod `C-000001`, `parties.PartyCodes` veritabanı sequence'inden gelir (eşzamanlı isteklerde çakışmaz; iptal edilen kayıt numarayı boşta bırakabilir). VKN/TCKN algoritmaları saf fonksiyon (`TaxNumber`), birim testli; vergi numarası isteğe bağlı, Firma yalnızca 10 haneli VKN, Şahıs 11 haneli TCKN ya da (şahıs firması) 10 haneli VKN girebilir. Aynı vergi numarasıyla ikinci kart engellenmedi (istenmedi; gerekirse uyarı olarak eklenir). Arama `GET /api/parties?q=`: unvan/kod/vergi no/telefon içinde geçen metin, büyük-küçük harf duyarsız (veritabanı collation'ı; Türkçe İ/i eşleşmesi collation'a bağlı), en çok 20 öneri; `q` 1-2 karakterse 400, hiç verilmezse kodla sıralı ilk 500 kart. Cari kartında pasifleştirme `IsActive` ile PUT içinde. Erişim (Identity): `UserBranchAccess` (kullanıcı × lokasyon = Görüntüle/İşlem; İşlem Görüntüle'yi kapsar), `GET/PUT /api/users/{id}/branch-access` (UsersView / UsersManage; PUT tüm listeyi değiştirir, var olmayan lokasyon, tekrar eden lokasyon ya da bilinmeyen düzey 400), `Identity.Contracts.IBranchAccess`. Karar: Yönetici rolündeki aktif kullanıcılar her var olan lokasyonda İşlem yapabilir sayılır (izinlerde olduğu gibi); pasif ya da bilinmeyen kullanıcı hiçbir erişime sahip değildir. Cihaz onayındaki `BranchId` artık `IBranchDirectory` ile doğrulanır. IP kuralı: `AppUser.WorkNetworkOnly` bayrağı kullanıcı kartında (oluşturma/güncelleme/liste); bayraklı kullanıcının girişinde şifre ve cihaz denetiminden sonra, giriş izninden önce `RemoteIpAddress` herhangi bir lokasyonun aralığına uymalı; adres bilinmiyorsa ya da hiçbir lokasyonda aralık yoksa giriş reddedilir (fail closed). Yalnızca girişe uygulanır, açık oturumlar her istekte denetlenmez. Karar: son aktif yönetici bu bayrakla kısıtlanamaz (kendini kilitlemesin). Ters vekil başlıkları 18'de. Varsayılan roller: `PermissionDefinition.DefaultRoles` + `StartingRoles` sabitleri; katalog senkronu yeni eklenen izni yalnızca ilk eklendiği çalışmada bu başlangıç rollerine verir (Lokasyon ve Cari görüntüleme üç rolün hepsine, Cari yönetimi Şube Sorumlusu ve Satış Personeli'ne, Lokasyon yönetimi yalnızca Yönetici'ye). Mevcut kurulumlarda da yeni izinler ilk açılışta bu rollere düşer. Test dikişi: IP için yalnızca test sunucusunda kayıtlı bir `IStartupFilter` (`TestRemoteIpStartupFilter`) `X-Test-Remote-Ip` başlığını `Connection.RemoteIpAddress`'e yazar; üretimde bu başlık okunmaz. Özel alanların (Gelenler...) oluşturulması ve olay altyapısı 09'a bırakıldı (denetleyici notu). Lokasyon seçiciler `GET /api/branches` kullandığı için Cihazlar/Kullanıcılar ekranlarındaki yöneticinin ayrıca `Organization.Branches.View` izni olmalı; yoksa ekran uyarı gösterir. Cari araması 5000 kartta 300 ms altında (test sunucusunda ölçüldü). Kapsam dışı: cari bakiye/hareket, e-posta/telefon biçim denetimi (e-posta hariç).

**2026-12-02 — son inceleme düzeltmesi (IP aralıklarının görünürlüğü).** İzinli IP aralıkları işyeri ağının haritası olduğu için `GET/POST/PUT /api/branches` yanıtlarında yalnızca `Organization.Branches.Manage` sahibine dolu gelir; yalnızca görüntüleme izni olana boş liste döner (izin `IAuthorizationService` + `PermissionPolicy.For` ile, Katalog'daki fiyat görünürlüğü gibi denetlenir). İç sözleşme `IBranchDirectory` aralıkları döndürmeye devam eder (Identity giriş denetiminde kullanır). Lokasyonlar ekranında "İzinli IP aralıkları" sütunu yalnızca yönetebilene gösterilir; görüntüleyen için boş sütun "aralık yok" gibi okunmasın diye gizlendi.
