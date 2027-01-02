# Otomasyon: Envanter MVP Planı (onaylandı: 30.11.2026)

## Bağlam

İşletme rulman, kayış, zincir, gres, kaplin, keçe gibi ürünlerin tedarik ve satışını yapıyor.
- İki lokasyon var: Mağaza (Merkez) ve Depo 1. Sistem daha fazlasını desteklemeli.
- 6 kullanıcı, yaklaşık 50.000 SKU.
- Stok bugün Excel'de tutuluyor (raf, marka, muhafaza kolonlarıyla). Bu Excel kesin doğru sayılmıyor: açılış verisi olarak kullanılacak, model ondan daha iyi tasarlanıyor.

Hedef, ASP.NET Core tabanlı modüler bir sistem (Inventory, CRM, Sales & Purchasing, Invoicing, Auth). Web (telefon dahil) ile ileride gelecek masaüstü uygulaması aynı backend'i kullanacak.

İlk teslim yalnızca **Envanter modülü**: raf bazlı stok, eşdeğer ürün araması, mal kabul ve raflama, toplama listeleri, transfer ve ikmal, müşteri siparişi ve ayırma, sayım, kime ne kadar satıldığını gösteren raporlar ve alım önerisi.

Repo boş (yalnızca `CLAUDE.md` ve `docs/agents/*` var), henüz git deposu değil.

---

## Alınmış kararlar

### 1. Mimari ve altyapı
- **Modüler monolit:** Tek MSSQL veritabanı; her modülün kendi şeması ve DbContext'i var. Modüller birbirine yalnızca `*.Contracts` projeleri ve in-process olaylar (outbox) üzerinden bağlanır.
- **Teknoloji:** .NET 10 LTS; ASP.NET Core Web API + Blazor WebAssembly PWA (MudBlazor), tek bir ASP.NET Core uygulamasında. UI bileşenleri bir Razor Class Library'de durur; ileride WPF + BlazorWebView masaüstü uygulaması aynı bileşenleri kullanır.
- **Önce web:** Masaüstü uygulaması sonraki sürümde gelir (uygulama içi sekmelerle). Web'de DIA'daki uygulama içi sekmeler yerine tarayıcı sekmeleri kullanılır.
- **Barkod:** iPhone kamerasıyla, web üzerinden (HTTPS şart). Ürün barkodu ile iç kod birlikte kullanılır. Raf etiketi QR kod olur, A4 etiket kağıdına basılır.
- **Anlık güncelleme:** SignalR; bildirimler yalnızca uygulama içinde (zil).
- **Barındırma:** hosting.com.tr VPS Medium (4 vCPU / 4 GB / 100 GB NVMe), Ubuntu 24.04, İstanbul veri merkezi, Caddy + systemd + SQL Server 2025 Express (veritabanı başına 50 GB). Alan adı hosting.com.tr'den `.com.tr`; uygulama `stok.<firma>.com.tr` adresinde, Caddy'nin kendisi alıp yenilediği Let's Encrypt sertifikasıyla (ADR 0006). Gece yedeği şifrelenip sunucu dışına gönderilir. Ayrıntı "Alan adı ve sunucu" bölümünde.
- **Çoklu firma:** Veri modeli CompanyId ile hazır; SaaS hedef değil.
- **Dil ve terimler:** Arayüz Türkçe, kod İngilizce. Terimler `GLOSSARY.md`'de, mimari kararlar `docs/adr/` altında.
- **Geliştirme süreci:** GitHub özel repo. Stok kuralları TDD ile yazılır; entegrasyon testleri LocalDB (SQL Server 2025) ile gerçek SQL Server motoruna karşı çalışır. Yayın elle yapılır (publish profili).
- **Kayıt tutma:** Ayrı audit log yok; tüm tablolarda Created/Updated By/At var. Stok hareket defteri değiştirilemez, hata ters kayıtla düzeltilir.

### 2. Kimlik ve yetki
- **Kimlik:** ASP.NET Core Identity (hash'li şifre, kilitleme). Web'de aynı origin cookie; masaüstü gelince token endpoint'i eklenir.
- **İzin:** `Modül.Özellik.İşlem` biçiminde (ör. `Inventory.PickList.Execute`, `Catalog.Search.View`). İzin kataloğu kodda tanımlı, açılışta veritabanına senkronlanır. Ekranda Modül › Özellik › İşlem ağacı olarak gösterilir. Uygulamaya giriş de bir izindir (`System.Session.Login`).
- **Kanal:** Her izin kanal bazında verilir: Telefon / Bilgisayar / Masaüstü uygulaması. Kanal **kayıtlı cihazdan** okunur: yeni cihaz ilk girişte "onay bekliyor" olur, yönetici bir kez onaylar, türünü ve izinli kullanıcılarını seçer. Tarayıcının bildirdiği cihaz türüne güvenilmez (iPhone'da "Masaüstü Web Sitesini İste" ile kendini Mac olarak tanıtır).
- **Rol + kişisel izin:** Etkin izin = rollerden gelenler + kişiye özel "Ver" − kişiye özel "Engelle". Engelle her zaman kazanır. "Etkin izinler" görünümü her iznin kaynağını gösterir.
- **Lokasyon erişimi:** Kullanıcı × lokasyon = Görüntüle / İşlem.
- **Giriş kısıtları (kullanıcı bazında):** Sadece işyeri ağı (lokasyon IP listesi) ve/veya sadece kayıtlı cihaz.
- **Ayrı izinler:** Satış fiyatı görme (`Inventory.Price.View`), maliyet görme (`Inventory.Cost.View`), tahsisi aşma (`Inventory.Allocation.Override`), Excel içe/dışa aktarım (özellik bazında `*.Import`, `*.Export`).
- **Başlangıç rolleri:** Yönetici, Şube Sorumlusu, Satış Personeli, Depo Personeli. Yönetici rolleri ve kişisel izinleri ekrandan düzenler.
- Kullanıcının gönderdiği RBAC ve eski sipariş ER'ları öneri olarak değerlendirildi: Policy katmanı yok, şifre Identity'de, Departman/Çalışan tabloları İK fazında.

### 3. Katalog
- **Ana Kod → Stok Kartı:** Ana kod (`6004`, `SPC 5300 Lw`) kategoriyi ve ölçüleri bir kez taşır. Stok kartı = ana kod + marka + tam kod (`6004 ZZ C3`) + iç kod (`RLM-000123`, sistem üretir) + barkodlar + alternatif kodlar. Kart marka bazlıdır (fiyat ve kalite farkı var).
- **Kategori özellik şablonu:** Hangi özelliklerin tutulduğunu ve hangilerinin ana kodu oluşturduğunu belirler.
  - Rulman: kod + d×D×B
  - V kayış: profil + uzunluk + uzunluk tipi
  - Triger: profil + uzunluk + genişlik
  - Gres, kaplin vb.: ana kod opsiyonel
- **Kayış Profilleri tablosu:** profil, tür (klasik / dar / triger / poly-V), yapı (düz / dişli), üst genişlik, yükseklik, varsayılan uzunluk tipi (klasik: Li, dar SP: Lw), Li↔Lw↔La farkları, eş profil (B≈BX, SPB≈XPB koşullu). İnç gösterimi (B53) alternatif kod olarak girilir.
- **Kart alanları:** marka, kategori, temel birim + ek birimler (katsayı), takip tipi (yok/lot/seri; varsayılan yok), lokasyon bazlı min/maks, tercih edilen tedarikçi, opsiyonel liste fiyatı (dövizli), not, opsiyonel fotoğraf (sunucu diskinde), aktif/pasif. Pasif kart aramada görünür ama yeni girişe kapalıdır.
- **Kesilerek satış:** Model makara/parça takibine hazır, şimdilik kapalı; zincirin temel birimi adet.

### 4. Eşdeğerlik ve arama
- **Kural:** Ana kod aynı + belirleyici eklerin anlamı aynı = eşdeğer. Rulman, lineer rulman ve kayışta otomatik hesaplanır; diğer ürünlerde elle eşdeğer grupları kullanılır.
- **Eşdeğerlik tabloları** yönetici ekranından (ve Excel ile) eklenir, çıkarılır, değiştirilir:
  1. **Ek Kod Sözlüğü:** ek (veya `G#` gibi basit kalıp), konum (önek/sonek), ürün grubu (kategori; alt kategorilerde geçerli, daha özel tanım genel olanı ezer), marka (opsiyonel), eşdeğerlik sınıfı, etki (nötr/belirleyici), açıklama. Aynı harf gruba göre farklı anlam taşır (B: kayışta profil, eğik bilyalıda 40°).
  2. **Sınıf ilişkileri:** koşullu eş sınıflar (ör. MUHUR-2 ~ MUHUR-2-TEMASSIZ).
  3. **Ana kod eşleri ve kuralları:** 68xx=618xx ve 69xx=619xx (kural); 3206=5206 (elle); UC205≈YAR205-2F ve UCP205≈SY25TF (koşullu); HR, 4T- gibi marka önekleri nötr; kayış eş profilleri. ORS 211≠6211 ve 62/22≠6222 asla otomatik eşlenmez.
  4. **Kart istisnaları:** iki kart arasında eşdeğer / değil / koşullu.
  5. **Eşdeğer grupları:** eksiz ürünler (gres, kaplin…) için elle.
  6. **Tanımsız Ekler** kuyruğu: ayrıştırılamayan ekler, kaç kartta geçtiği, tek tıkla sözlüğe ekleme.
  - Değişiklikte etkilenen kartların anahtarları arka planda yeniden hesaplanır; arama hemen yeni sonucu verir.
- **İlk sözlük:** Kullanıcının ek kod listesi şu düzeltmelerle yüklenir:
  - Tüm gres ekleri nötr.
  - Temassız keçe (2RSL, 2RZ, LLB, VV) ayrı sınıf, 2RS ile koşullu.
  - S öneki konum + marka ile çözülür.
  - G10/G20/G40/G100 (bilye hassasiyet sınıfı) nötr.
  - Kayış satırları (A, B, SPZ, HTD, 8M…) ek değil profildir, Kayış Profilleri tablosuna taşınır; malzeme (PU, PVC) ve açık uç (L) kayış eki olarak kalır.
  - Lineerdeki seri kodları (LM, LME, MGN, HGH…) ek değil ana kodun parçasıdır.
- **Normalize:** Büyük harf; boşluk, `-` ve `.` silinir; iki rakam arasındaki `/` ve inç kesri korunur.
- **Arama (yazdıkça):** Önce kesin tanımlayıcılar (barkod, iç kod, alternatif kod). Son yazılan parça tamamlanmamış sayılır (`6004 2R` → 2RS, 2RSH, 2RZ…). Sonuç katmanları:
  1. Tam eşdeğerler (`6004 2RS`, `6004DDU`, `6004 LLU`…)
  2. Koşullu eşdeğerler (`6004 2RSL`…)
  3. Aynı ana kodda sorgudaki ekleri içeren varyantlar (`6004 2RS C3`, `6004 2RS C4`)
  4. Aynı ana koddaki diğer varyantlar (`6004 ZZ`, `6004`)
  5. Aynı ebat, farklı ana kod (aynı d×D×B)
  - Katman içinde satılabilir stoğu olanlar önce (önce bulunulan lokasyon), sonra koda göre.
- **Ölçü araması:** `20x42x12` (d×D×B), `20x42`, `17x1350` (kayış üst genişlik × uzunluk → düz ve dişli V kayışlar birlikte).
- **Kayış araması:** `SPC 5300 Lw`, `SPC5300`, `B 1350 Li`. Uzunluk tipi yazılmazsa profilin varsayılan tipi önce, diğer tiplere çevrilmiş karşılıklar sonra gelir (tip etiketiyle).
- Ek kod filtre çipleri ve ölçü filtresi var. Arama dizini bellekte tutulur (katalog değişince güncellenir), stok kolonları SQL'den gelir; hedef 300 ms altı.

### 5. Stok, lokasyon ve alanlar
- **Lokasyon → Raf.** Lokasyonsuz stok olamaz; raf kapasitesi modellenmez.
- **Raf kodu serbest** (AB01, PALET-1…). Sistem kalıp ayrıştırmaz, koda göre doğal sıralar. Raflar tek tek, liste yapıştırarak, Excel ile ya da açılış aktarımında otomatik açılır. Etikette QR + "MAĞAZA · AB01" yazar.
- **Özel alanlar** (her lokasyonda otomatik):
  - **Gelenler:** kontrolü bitmiş, raflanmayı bekleyen mal.
  - **Gidecekler:** çıkmaya hazır mal; her satırı bir belgeye bağlı (müşteri siparişi veya giden transfer). Müşteri gelip alırsa teslim buradan yapılır.
  - **Ayrılanlar:** müşterisi belli ayırmalar (varsayılan yalnızca Mağaza'da; lokasyon ayarı).
  - **Hasarlı/Bozuk:** satılamaz; sonra fire, tedarikçiye iade ya da rafa geri (muhafaza güncellenerek).
  - **Yoldaki:** sanal; lokasyonlar arasında araçta olan mal.
  - **Tedarikte** bir alan değildir: Satın Alma fazında açık satın alma siparişlerinden hesaplanan "beklenen" kolonu olur. MVP'de yok.
- **Muhafaza durumu** bakiye anahtarının parçasıdır.
  - Tanımlanabilir liste ve tüketim önceliği: Açık(1), Açık Poşetli(2), Kendi Poşet (Açık)(3), Poşetli(4), Kendi Poşet(5), Kutulu(6), Belirtilmemiş(6).
  - Mal kabulde varsayılan Kutulu.
  - Takip kategori bazında açılır (varsayılan rulman ve lineer rulmanda açık).
  - Muhafaza Değiştir işlemi var; sayımda satır bazında girilir; aramada renkle gösterilir.
- **Parti** = giriş tarihi + opsiyonel lot, tedarikçi, kaynak belge, alış fiyatı (döviz + kur). **Üretim tarihi tutulmaz.**
- **Akıllı seçim** (öneri, engel değil): işlem yapılan lokasyon → muhafaza önceliği → giriş tarihi (eski önce) → eşitlikte raf kodu. Partisi ayırt edilemeyen çıkışta en eski parti düşülür.
- **Satılabilir** = Raflar + Gelenler − toplanmamış sipariş tahsisi. Ayrılanlar, Gidecekler, Yoldaki, Hasarlı ve Kontrolde (kontrolü bitmemiş mal kabul) ayrı kolonlarda gösterilir.
- Rafta ve alanlarda negatif stok yasak. Sayım kilitli raftan çıkış yapılamaz. Onaylı belge silinmez, gerekçeyle iptal edilir.
- **Ayırma süresi** dolunca kendiliğinden düşmez; sistem uyarır, yetkili uzatır ya da iptal eder.
- **Maliyet:** Alış fiyatı opsiyoneldir; hareket kaydında saklanır, `Inventory.Cost.View` izniyle görünür.

### 6. Belgeler ve akışlar
- **Mal kabul:**
  1. Gelenler ekranında yeni Mal Kabul açılır (`MK-000123`; tedarikçi, fatura/irsaliye no, tarih). Durum: "Geldi – kontrol bekliyor".
  2. Satırlar girilir: ürün (tara/ara; sistemde yoksa hızlı yeni kart), belgedeki miktar, sayılan, hasarlı, muhafaza, opsiyonel alış fiyatı.
  3. Kontrol tamamlanınca sayılan sağlam miktar Gelenler'e, hasarlı miktar Hasarlı'ya girer. Fark varsa satır bazında uyuşmazlık açılır (eksik/fazla/hasarlı); sayılan miktar esastır.
  4. Raflama listesi oluşur. Öneri, ürünün o lokasyonda zaten bulunduğu raflardır. Çalışan rafı ve miktarı değiştirebilir; "Depoya gönder" transfer açar.
  5. Uyuşmazlık yoksa belge kendiliğinden kapanır; varsa sorumlu onaylar ya da tedarikçiye iade eder.
- **Toplama listeleri (tüm çıkışlar):**
  - Sistem raf, parti, muhafaza ve miktar önerir; çalışan bunları değiştirebilir.
  - "Bulunamadı/Eksik" işaretlenirse o raf için sayım görevi açılır. Raf sayılana kadar önerilerde sona düşer; kalan miktar için başka raf önerilir.
  - Liste telefonda (raf QR → ürün → adet) ve A4'te kullanılır; satırlar raf koduna göre sıralıdır.
- **Stok Çıkış:** Sat / Müşteri için ayır / Fire / İç kullanım. Müşteri adı yazdıkça cari listesi açılır. Birim fiyat + döviz opsiyoneldir; yetkisi olana bu müşteriye son satış fiyatı gösterilir.
- **Tezgah satışı, ürün depoda:** "Depodan getir" seçilir → satışa bağlı acil sipariş ve depo toplama listesi oluşur → toplanan ürün Yoldaki'ye geçer → mağazada tek adımda "Teslim Et" ile müşteriye satılır.
- **Müşteri Siparişi** (tek belge, iki tür):
  - Ayırma → Ayrılanlar; müşteri sonradan ürün ekleyebilir.
  - Sipariş → tahsis → toplama → Gidecekler.
  - Ayırma tek tıkla siparişe dönüşür ya da doğrudan teslim edilir.
  - Teslim kısmi olabilir; teslim edilen miktar satış olarak düşer ve müşteri raporlarına girer.
  - İptal veya değişiklikte çıkan ürünler Rafa Geri Al listesine düşer; sistem önceki rafı önerir.
  - Başka lokasyondan karşılanan kalemler bağlı transferle teslim lokasyonunun Gidecekler alanına girer.
  - Dağıtım listesi yazdırılır; araç ve şoför kaydı yok.
- **Transfer ve ikmal:**
  - Öneri listesi: mağazada min seviyenin altında olup depoda bulunan ürünler. Min/maks tanımlı değilse liste elle yapılır.
  - Akış: transfer + depo toplama listesi → Yoldaki → mağazada Teslim al → Gelenler → raflama.
  - Mağazada yer yoksa Gelenler'den "Depoya gönder" yapılır; mal araç kalkana kadar Gidecekler'de transfere bağlı bekler.
  - Teslim alırken fark çıkarsa uyuşmazlık açılır. Transfer bir sevk fişi basar (e-İrsaliye sonra gelir).
- **Sayım:** Döngüsel (raf bazlı) ve dönemsel tam sayım. Sayım kördür. Sayım sürerken o raftan çıkış kilitlenir. Fark onaydan sonra düzeltme hareketine dönüşür. Sayım görevleri Bekleyen İşler'de görünür.
- **Diğer işlemler:** Stok Giriş, Raf Taşı, Raf Düzelt (gerekçe: yanlış raf), Muhafaza Değiştir, Hasarlıya Al.

### 7. Raporlar, fiyat ve alım önerisi
- **Satış miktar raporları MVP'de:** Müşteri × Ürün, Ürün × Müşteri, Eşdeğer Grup Satışı (dönem filtreli).
- **Fiyatlar opsiyonel:** Girilmişse raporlarda tutar kolonları çıkar ve fiyatsız satır sayısı belirtilir (`Inventory.Price.View` ile).
- **Satış hızı** (30/90/365 gün) ve **Alım Önerisi** = aylık ortalama satış × hedef ay − satılabilir stok. Hedef ay kategori bazında ayarlanır, varsayılan 3. Talep eşdeğer grup bazında toplanır.
  - **Not (2026-12-30, ADR 0025):** formül artık aylık ortalama satış × hedef ay + bekleyen sipariş − eldeki'dir; eldeki bütün lokasyonların toplamıdır ve satılabilirden geniştir. Hedef ay boş bırakılabilir: üst kategoriden, hiçbirinde yoksa 3.
- **Diğer raporlar:** Stok Durumu (lokasyon/raf/parti/muhafaza), Raf İçeriği, Hareket Geçmişi, Min Altı / Maks Üstü, Hareketsiz Stok, Açık/Eski Muhafazalı Ürünler, Uyuşmazlıklar, Sayım Farkları ve Bulunamayanlar, Süresi Dolan Ayırmalar.

### 8. Excel içe/dışa aktarım (T1)
- Tüm listelerde Excel'e aktarım (yetkiyle).
- İçe aktarım şablon üzerinden yapılır: şablon indir → doldur → deneme modunda hata raporu → onayla yaz. Şablonlar:
  - Ürün kartları; ana kodlar ve ölçüler
  - Ek kod sözlüğü, sınıf ilişkileri, ana kod eşleri, kart istisnaları ve eşdeğer grupları
  - Kayış profilleri
  - Raflar, cariler, min/maks
  - Açılış stoğu
- **Açılış stoğu:**
  - Her (Marka + Ürün Adı) bir kart olur (iç kod otomatik).
  - Aynı kart + raf + muhafaza + giriş tarihi satırları birleşir (AA07: 2 + 16 → 18).
  - Eksik raflar açılır, tanımsız ekler raporlanır.
  - Parti giriş tarihi şablondaki opsiyonel "Giriş Tarihi" kolonundan alınır, yoksa açılış tarihi olur. Mevcut Excel'deki Üretim Tarihi kullanılmaz.
  - Ardından raflar döngüsel sayımla doğrulanır (tam açılış sayımı yerine).

### 9. Sonraki fazlar (MVP sonrası)
**2027-01-01 sahip kararı:** yalnız **CRM** ve ardından **masaüstü uygulaması** yapılır. Satın Alma, Satış, Cari hesap ve Faturalama şimdilik iptaldir (fiyat kaynağı sırası ve kur maddeleri de onlarla birlikte); aşağıdaki maddeleri, ileride yeniden açılırsa diye durur. CRM kararları `.scratch/crm/`, masaüstü kararları `.scratch/masaustu/sorular.md` altındadır. **2027-01-02:** ikisi de yapıldı; sıradaki iş canlıya geçiştir (`.scratch/t1-excelin-yerine/issues/18-canliya-gecis.md`).

**Aynı gün eklenenler:** yöneticinin girdiği genel kur (sipariş ve teslimde önerilir, elle değişir) ve müşteriye özel iskontonun teklifte kendiliğinden gelmesi CRM'e. Cari hesap (bakiye, tahsilat) ile ayrı bir müşteri iadesi belgesi önce istendi, aynı gün yeniden iptal edildi: iade malı bugünkü ekranlarla stoğa döner. Satın Alma, Satış'ın kalanı ve Faturalama iptal kalır.

- **Fiyat kaynağı sırası:** geçerli teklif → müşteriye özel fiyat → grup iskontosu → dövizli liste fiyatı. Ekranda fiyatın kaynağı gösterilir. İskonto sınırının üstü `Sales.Discount.Override` izni ister.
- **Kur:** Fatura tarihindeki TCMB kuru öneri olarak gelir; kullanıcı belirler. Cari TL tutulur. Maliyet yöntemi hareketli ağırlıklı ortalama.
- **CRM:** Firma kartı, birden çok yetkili kişi (görevleriyle) ve elle girilen aktivite kayıtları; tarihli görev yok. Teklif dövizli verilir; geçerlilik tarihi, revizyon geçmişi, PDF çıktısı ve alternatif kalem desteği olur; tek tıkla siparişe dönüşür.
- **Satış:** Tezgahtan hızlı satış (irsaliyeli fatura); Sipariş → Hazırlık → Teslim → Fatura akışı; kısmi teslim; bir fatura birden çok teslimatı kapsayabilir; iade `Sales.Return` izni ister ve faturaya bağlıdır.
- **Cari hesap:** Tek cari kartı müşteri ve tedarikçi rolünü birlikte taşır. Tahsilat ve ödeme takibi (nakit, kart, havale, mahsup). Kredi limiti uyarısı. Çek/senet sonraki faza kaldı.
- **Satın alma:** Öneri → satın alma siparişi → mal kabul siparişten doldurulur. "Tedarikte (beklenen)" kolonu açık siparişlerden hesaplanır. Kartta tercih edilen tedarikçi ve tedarikçinin ürün kodu tutulur.
- **Faturalama:** GİB UBL-TR belgesi sistem içinde üretilip saklanır. eLogo entegrasyonu canlıya geçmeden önce eklenir (adaptör arkasında). Mali müşavire dönemlik Excel verilir.
- **Masaüstü uygulaması:** WPF + BlazorWebView, aynı bileşenler, uygulama içi sekmeler, "Masaüstü uygulaması" kanalı ve cihaz kaydı. Yapıldı (2027-01-02, ADR 0034-0037); pencere sormadan yazdırma sonraya bırakıldı (`.scratch/masaustu/issues/06-yazdirma.md`).

---

## Çözüm yapısı

```
Otomasyon.slnx
src/
  Host/Otomasyon.Api                 ASP.NET Core host: modülleri birleştirir; kimlik, yetki, cihaz kaydı, SignalR hub; WASM dosyalarını sunar
  Web/Otomasyon.Web.Client           Blazor WASM PWA (MudBlazor), kamera ile tarama (zxing-wasm JS interop)
  Web/Otomasyon.Web.Ui               Razor Class Library: ortak bileşenler (ileride masaüstü de kullanacak)
  BuildingBlocks/
    Otomasyon.SharedKernel           Entity tabanı, Result, domain olayları, Quantity/Money tipleri
    Otomasyon.Infrastructure         EF Core tabanı, outbox, audit interceptor, Excel (ClosedXML), QR (QRCoder)
  Modules/<Ad>/Otomasyon.Modules.<Ad>            Domain + Application + Infrastructure + Endpoints (internal)
  Modules/<Ad>/Otomasyon.Modules.<Ad>.Contracts  Dışarıya açık DTO'lar, arayüzler, entegrasyon olayları
     Ad ∈ { Identity, Organization, Parties, Catalog, Inventory, Reporting, Jobs }
tests/
  Otomasyon.Modules.Catalog.Tests     Eşdeğerlik, ayrıştırma, arama katmanları, kayış ve ölçü araması
  Otomasyon.Modules.Inventory.Tests   Stok kuralları ve belge yaşam döngüleri (TDD)
  Otomasyon.Modules.Identity.Tests    İzin değerlendirme: rol, kişisel Ver/Engelle, kanal, lokasyon
  Otomasyon.IntegrationTests          LocalDB (SQL Server 2025): eşzamanlılık, migration'lar, Excel içe aktarımı
  Otomasyon.ArchitectureTests         Modüller birbirinin yalnızca Contracts projesine bağlanabilir
deploy/
  server-setup.sh                     VPS kurulumu (Ubuntu): .NET çalışma zamanı, systemd servisi, SQL Server Express, Caddy, ufw
  publish.sh                          Yayın: publish çıktısını sunucuya kopyalar, servisi yeniden başlatır
  backup.sh                           Gece yedeği: tam yedek, şifreli arşiv, sunucu dışına gönderim, saklama süresi
docs/adr/                             0001 modüler monolit · 0002 eşdeğerlik anahtarı ve arama katmanları · 0003 stok bakiyesi anahtarı · 0004 kimlik, izin kataloğu, kanal ve cihaz · 0005 barındırma (yerine 0006) · 0006 Ubuntu barındırma
GLOSSARY.md
```

**Uygulama notları**
- **Şemalar:** `identity`, `org`, `parties`, `catalog`, `inventory`, `reporting` (raporlar için salt okunur view'ler).
- **Yetki denetimi:** Her istekte izin, isteğin kanalı için sunucuda policy ile kontrol edilir. Lokasyon kapsamı handler'larda doğrulanır, giriş kısıtları oturum açarken uygulanır. Kanal, imzalı ve HttpOnly bir cihaz çerezinden okunur.
- **Eşdeğerlik anahtarı:**
  1. Kod normalize edilir.
  2. Kategoriye göre ayrıştırılır: ana kod + önekler + sonekler. Sözlük kategori kapsamı, konum ve markaya göre uygulanır; en uzun eşleşme alınır.
  3. Ana kod, eş ve kural tablolarından geçirilerek kanonik hale getirilir.
  4. Anahtar = kanonik ana kod + sıralı belirleyici sınıflar. Kayışta uzunluk referans tipe çevrilir.
  5. Tanımsız ek bulunursa kart `ParseStatus = Belirsiz` olur ve Tanımsız Ekler kuyruğuna düşer.
- **Stok kaydı:** Tüm hareketler tek bir domain servisinden geçer: `StockPosting.Post(operation)`. Tek transaction içinde doğrulama (negatif stok, sayım kilidi, tahsis, yetki), değiştirilemez hareket satırları ve bakiye güncellemesi (UPDLOCK veya rowversion ile) yapılır.

## Envanter MVP veri modeli (özet)

**Organization**
- `Company`
- `Branch` (Lokasyon: Mağaza/Depo tipi, izinli IP listesi, Ayrılanlar alanı açık mı)

**Identity**
- `AppUser` (Identity tabanlı; RestrictToWorkplace, RequireRegisteredDevice)
- `Role`, `UserRole`
- `RolePermission(RoleId, PermissionKey, Channels)`
- `UserPermission(UserId, PermissionKey, Channels, Grant|Deny)`
- `UserBranchAccess(UserId, BranchId, View|Operate)`
- `Device`: ad, tür (Telefon/Bilgisayar/Masaüstü), lokasyon?, durum, izinli kullanıcılar, son görülme
- `UserFavorite` (favori ekran ve raporlar)

**Parties**
- `Party`: Kod, Unvan, Tür, VKN/TCKN, VD, Tel, E-posta, Adres, IsCustomer, IsSupplier, Aktif

**Catalog**
- `Category`: ağaç, kod öneki, özellik şablonu, muhafaza takibi, hedef ay (varsayılan 3), eşdeğerlik modu (otomatik/elle)
- `AttributeDefinition`: kategori, ad, birim, tip, ana koda dahil mi, aranır mı
- `Brand`
- `ProductFamily` (Ana Kod): BaseCode, CanonicalBaseCode, CategoryId + `FamilyAttributeValue` (sayısal değerler indeksli)
- `BeltProfile` (Kayış Profilleri)
- `BaseCodeAlias` / `BaseCodeRule`: tam veya koşullu
- `Product` (Stok Kartı): InternalCode, FamilyId?, BrandId, Designation, NormalizedDesignation, Name, EquivalenceKey, ParseStatus, EquivalenceGroupId?, UnitId, TrackingType, PreferredSupplierId?, ListPrice?/Currency?, Photo, Note, IsActive
- `ProductBarcode`, `ProductAltCode` (OEM, eski kod, tedarikçi kodu, inç gösterimi; normalize edilmiş)
- `ProductAffix`: kartın ayrıştırılmış ekleri
- `AffixDefinition` (Ek Kod Sözlüğü): Token/kalıp, Position, CategoryId, BrandId?, EquivalenceClass?, Effect (nötr/belirleyici), Description
- `EquivalenceClassRelation`: koşullu sınıf çiftleri
- `EquivalenceOverride(ProductA, ProductB, Eşdeğer|Değil|Koşullu, Not)`
- `EquivalenceGroup`: elle eşdeğer grubu
- `Unit`, `ProductUnit` (çevrim katsayısı)

**Inventory**
- `Bin` (Raf/Alan): BranchId, Code, Kind (Raf/Gelenler/Gidecekler/Ayrılanlar/Hasarlı/Yoldaki), IsActive, CountLockId?
- `StorageCondition` (Muhafaza Durumu): Ad, Öncelik, Varsayılan
- `Batch` (Parti): ProductId, ReceiptDate, LotNo?, SupplierId?, SourceDoc, UnitCost/Currency/Rate?
- `StockQuant` (Bakiye): (ProductId, BinId, BatchId, ConditionId, DocumentRef?) → Quantity decimal(18,3), RowVersion
- `StockMovement` + `StockMovementLine`: değiştirilemez. Satırda ürün, miktar, kaynak raf/parti/muhafaza → hedef raf/muhafaza, gerekçe, cari, kaynak belge, opsiyonel birim fiyat/döviz/kur
- `MinMax(ProductId, BranchId)`
- Belgeler:
  - `GoodsReceipt` (+Line, Discrepancy): Geldi – kontrol bekliyor → Kontrol tamamlandı → Raflandı → Kapandı / İade
  - `PickList` (+Line): tür Raflama/Toplama; satırda önerilen ve gerçekleşen raf/parti/muhafaza/miktar; durum Bekliyor/Tamam/Eksik/Bulunamadı
  - `CountTask`: "bulunamadı" gibi durumlardan açılan raf sayım görevi
  - `Transfer` (+Line): Hazırlanıyor → Yolda → Teslim alındı (kısmi olabilir)
  - `CustomerOrder` (+Line, Allocation): tür Ayırma/Sipariş; öncelik Normal/Acil; ExpiresAt; teslim lokasyonu; satırda kaynak lokasyon ve opsiyonel fiyat
  - `Delivery` (+Line): kısmi teslim ve dağıtım listesi
  - `CountSession` (+Line)
  - `StockOperation`: Giriş / Çıkış (Sat, Fire, İç kullanım) / Raf Taşı / Raf Düzelt / Muhafaza Değiştir / Hasarlıya Al; gerekçe

## Ekranlar (MVP)

**Ana sayfa (DIA'dan uyarlama)**
- Üst çubuk: arama (ürün, barkod, raf, ekran) + kamera ile tarama, lokasyon seçici, bildirimler, kullanıcı menüsü.
- Yetkiye ve kanala göre süzülen kutucuklar.
- Paneller:
  - **Bekleyen İşler:** raflanacak, toplanacak, gelecek transfer, rafa geri alınacak, süresi dolan ayırma, sayım görevi, tanımsız ek, onay bekleyen cihaz ve belge
  - **Favori Ekranlar** ve **Favori Raporlar** (yıldızla eklenir)
- Mobilde alt çubuk: Ara / Tara / Görevler / Menü. Tek "Tara" butonu: raf QR'ı okutulursa raf içeriği, ürün barkodu veya iç kod okutulursa ürün açılır.
- Her belge türünün bir "Liste" ve bir "Ayrıntılı Liste" (kalem bazında) görünümü var.

| Grup | Ekranlar |
|---|---|
| Stok | Ürün Ara · Ürün Kartları · Ana Kodlar · Raf Sorgula · Stok Durumu |
| Depo işlemleri | Gelenler & Mal Kabul (+Uyuşmazlıklar) · Raflama Listeleri · Toplama Listeleri · Transfer & İkmal · Raf Taşı/Düzelt · Muhafaza Değiştir · Sayım & Sayım Görevleri · Stok Giriş/Çıkış · Hasarlı/Bozuk · Rafa Geri Al |
| Müşteri | Müşteri Siparişi & Ayırma · Ayrılanlar · Gidecekler & Teslim · Dağıtım Listesi · Cari Kartlar |
| Eşdeğerlik | Ek Kod Sözlüğü · Sınıf İlişkileri · Ana Kod Eşleri · Kart İstisnaları · Eşdeğer Grupları · Tanımsız Ekler |
| Tanımlar | Lokasyonlar & Raflar (+etiket) · Kategoriler & Özellik Şablonları · Kayış Profilleri · Markalar · Birimler · Muhafaza Durumları · Gerekçeler |
| Sistem | Kullanıcılar · Roller & İzinler · Kişisel İzinler · Cihazlar · IP Kuralları · İçe/Dışa Aktarım |

Raporlar 7. bölümde. Tüm listelerde filtre ve Excel'e aktarım (yetkiyle) var.

## Teslimat planı

İş maddeleri `.scratch/<özellik>/` altında tutulur (CLAUDE.md'deki yerel issue tracker).

- **Faz 0 – Altyapı**
  - git init + GitHub özel repo
  - Solution iskeleti ve mimari testleri
  - GLOSSARY.md ve ADR 0001–0006
  - Geliştirme bilgisayarında iPhone testleri için geçici HTTPS tüneli
  - Alan adı satın alma (kullanıcı)
- **T1 – "Excel'in yerine geçsin"**
  - Identity ve yetki: roller, kişisel izinler, kanal ve cihaz kaydı, lokasyon erişimi, IP kuralı
  - Organization ve Cari
  - Katalog: ana kod, kart, marka, kategori + özellik şablonları, kayış profilleri
  - Eşdeğerlik tabloları, anahtar hesaplama, Tanımsız Ekler
  - Arama (katmanlı, yazdıkça, ölçü, kayış) ve Raf Sorgula
  - Raflar ve etiketler
  - Excel içe aktarım şablonları, genel dışa aktarım, açılış stoğu aktarımı
  - Stok Giriş/Çıkış (Sat / Fire / İç kullanım, opsiyonel fiyat), Raf Taşı/Düzelt, Muhafaza Değiştir, Hasarlıya Al
  - Raf sayımı (döngüsel, kör, onaylı): açılış stoğunu doğrulamak için
  - Hareket Geçmişi ve Stok Durumu
  - SignalR
  - **Canlıya geçiş:** VPS satın alma (kullanıcı), kurulum betiği, DNS, HTTPS, gece yedeği, açılış aktarımı; Excel bırakılır. **2026-12-21 sahip kararı: canlıya geçiş T2 sonrasına ertelendi; önce T2 yapılır (`.scratch/t2-is-akislari/`), canlıya geçiş (T1 iş 18) en sonda.**
- **T2 – İş akışları**
  - Mal kabul, uyuşmazlık, raflama listesi
  - Toplama listeleri (düzenlenebilir, bulunamadı → sayım görevi); tezgah satışında depodan getir
  - Transfer ve ikmal
  - Müşteri siparişi ve ayırma, tahsis, Gidecekler, teslim, dağıtım listesi, rafa geri al
  - Dönemsel tam sayım ve sayım görevleri
  - Satış miktar raporları ve alım önerisi
  - Bildirimler ve Bekleyen İşler paneli (zil sayaçları 17'de canlı; saklama ve okundu T2)
- **Sonraki fazlar:** CRM → Masaüstü uygulaması. Satın Alma, Satış ve Faturalama (UBL-TR / eLogo) 2027-01-01'de şimdilik iptal edildi.

## Alan adı ve sunucu: satın alma ve kurulum

Fiyatlar hosting.com.tr'den alındı (Kasım 2026). KDV'nin dahil olup olmadığı sayfada yazmıyor.

1. **Alan adı (şimdi; kullanıcı satın alır):** Domain Sorgulama'da `<firma>.com.tr` aranır, 1 yıllık sepete eklenir, kayıt sahibi olarak firma unvanı ve vergi no girilir. İlk yıl $1,99, yenileme $12,99/yıl. Belge gerekmez; WHOIS gizliliği ve DNS yönetimi ücretsiz. TRABİS, boş görünen bazı adları yine de reddedebilir.
2. **VPS (T2 sonrasındaki canlıya geçişten yaklaşık 2 hafta önce; kullanıcı satın alır; 2026-12-21 kararı):** VPS Medium, **Ubuntu 24.04**, Türkiye (İstanbul). 24 ay peşin $7,99/ay (toplam 9.779,76 ₺) ya da aylık $11,99. Windows lisansı, kontrol paneli ve ek uygulama seçilmez; KDV sepette kontrol edilir. Ek yedek paketi gerekmez. Geliştirme süresince iPhone testleri geçici HTTPS tüneliyle yapıldığından VPS'e erken ödeme yapılmaz.
3. **DNS:** `stok` adlı A kaydı VPS'in IP adresine yönlendirilir.
4. **Kurulum** (`deploy/server-setup.sh`, kullanıcı SSH ile bağlanıp çalıştırır):
   - .NET 10 ASP.NET Core çalışma zamanı ve uygulamanın systemd servisi (yalnızca localhost'ta dinler)
   - SQL Server 2025 Express (Linux); 1433 dışarı kapalı, yönetim SSH tüneliyle
   - Caddy: ters vekil, Let's Encrypt sertifikasını kendisi alır ve yeniler
   - Güvenlik duvarı (ufw): 80/443 açık, SSH yalnızca anahtarla ve işyeri IP'sinden
   - Otomatik güvenlik güncellemeleri
   - Gece yedeği (`deploy/backup.sh`, cron): tam yedek, şifreli arşiv, sunucu dışı hedef (hosting.com.tr FTP Backup ya da bulut depolama; canlıya geçişte seçilir), 30 gün saklama
5. **Yayın:** `dotnet publish` çıktısı sunucuya kopyalanır (`deploy/publish.sh`), servis yeniden başlatılır. İlk açılışta yönetici hesabı ve ilk cihaz kaydı yapılır.
6. **Yaşam döngüsü:** .NET 10 desteği Kasım 2028'de biter; Ubuntu 24.04'ün standart desteği 2029'a kadar sürer. 2028'de bir sonraki .NET LTS sürümüne geçiş planlanır.

Karar ADR 0006'da (ADR 0005'teki Windows kararının yerine geçti).

## Doğrulama

- **Birim testleri (TDD)**
  - Eşdeğerlik:
    - `SKF 6204-2RSH = FAG 6204-C-2HRS = NSK 6204DDU = NTN 6204LLU = ORS 6204 2RS`
    - `6204 ZZ C3 ≠ 6204 ZZ`
    - `ORS 6004 ZZ G100 C3 = 6004 ZZ C3` (G100 nötr)
    - `6806 = 61806`, `62/22 ≠ 6222`, `ORS 211 ≠ 6211`
    - `6004 2RSL` ile `6004 2RS` koşullu eşdeğer
    - "B" eki kayışta profil, eğik bilyalıda 40° olarak ayrıştırılır
    - Sözlük değişince etkilenen anahtarlar yeniden hesaplanır
  - Arama:
    - `6004 2RS` → tam → koşullu → `2RS C3`/`2RS C4` → diğer varyantlar → aynı ebat sırası
    - `6004 2R` önek eşleşmesi
    - `SPC 5300 Lw`; `17x1350` → `B 1350 Li` ve `BX 1350 Li`; `20x42x12`
  - Yetki:
    - Rol izni + kişisel Engelle → izin yok
    - Yalnızca Telefon kanalında verilen izin bilgisayarda reddedilir
    - Onaysız cihaz giriş yapamaz
    - Lokasyonda İşlem yetkisi olmayan kullanıcı çıkış yapamaz
  - Stok kuralları: negatif stok, sayım kilidi, tahsis ve override, akıllı seçim (lokasyon → muhafaza → giriş tarihi), parti tüketimi
  - Belge yaşam döngüleri:
    - Mal kabul: miktar eşitse doğrudan raflama; eksikse uyuşmazlık açılır ve stokta sayılan miktar olur
    - Toplama listesinde raf/miktar değişikliği; "Bulunamadı" → sayım görevi
    - Ayır → sipariş → kısmi teslim → iptal → rafa geri al
    - Tezgah satışında depodan getir
    - Transfer
- **Entegrasyon testleri**
  - Aynı bakiyeden iki eşzamanlı çıkışta stok negatife düşmemeli
  - Modül şemalarının migration'ları
  - Açılış aktarımı: AA07'deki 2 + 16 adet 18'de birleşir; GG01'deki iki satır (üretim tarihi yok sayılır) tek partide 20 olur; tanımsız ekler raporlanır
- **Mimari testleri:** Modüller arasında Contracts dışında referans olmamalı.
- **Manuel uçtan uca test (iPhone, HTTPS)**
  - Raf QR'ı ve ürün barkodu taranır
  - Cihaz kaydı ve kanal izinleri: telefonda yalnızca toplama listesini gören kullanıcı
  - Mal kabul → raflama → sipariş → toplama → Gidecekler → teslim akışı yürütülür
  - Değişiklik ikinci cihazda SignalR ile anında görünür
  - Performans: 50.000 kartın içe aktarım süresi ölçülür; arama 300 ms altında kalır
