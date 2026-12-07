# Arama, katalogun bellekteki dizini üzerinde katmanlarla yapılır; stok her aramada SQL'den eklenir

Ürün Ara (issue 08) her tuş vuruşunda çalışır ve 50.000 kartta 300 ms altında yanıt vermelidir. ADR 0002 eşdeğerliği kayıtta hesaplanan anahtara bağladı ve tam metin aramasını reddetti. Bu ADR, aramanın o anahtarın üzerinde nasıl çalıştığını kaydeder.

- **Dizin süreç içinde ve tektir** (`CatalogSearchIndex`, Catalog modülü). Uygulama açılırken arka planda kurulur. Kart, ana kod, sözlük, istisna, grup, kategori, marka, birim ve kayış profili tutulur, stok tutulmaz. Kayıt işlemi bittikten sonra, aynı istekte `ICatalogChangeFeed` olayıyla güncellenir; kayıttan dönen istekte arama kendi yazdığını bulur. Bir kartın iki yenilemesinden **sonra okuyan kazanır** (bilet). Kurulum sürerken gelen yenilemeler not edilir ve yeni veri devreye girince yeniden uygulanır.
- **Okuma tek kilit altında, bekleme yok.** Arama planını okuma kilidi altında kurar: kimlik çözümü, okumalar, katmanlar, süzgeç sayıları. Ardından kilit dışında **tek** `IStockAvailability.GetAsync` çağrısıyla tutulan adayların stoğunu alır ve sıralayıp sayfalar. Catalog veritabanına arama başına sorgu gitmez (`SearchIndexTests` sayar).
- **Kendini onarır.** Başarısız bir yenileme loglanır ve dizini kirli işaretler. Beş dakikada bir imza karşılaştırması (sürüklenme denetimi) veritabanıyla farkı yakalar ve dizini sıfırdan kurar. Kurulum sırasında aramalar eski veriyle sürer.
- **Katmanlar** (ADR 0002): tam eşdeğer → koşullu → aynı ana kodda yazılan eklerle → aynı ana kodun diğer varyantları → aynı ebat. Kimlik (barkod, iç kod, alternatif kod) önce çözülür. Ölçü sorgusu (`20x47x14`, `17x1350`) ve düz metin ayrı gruplardır. İki türlü okunan kod (`6082RS`) her okuma için **etiketli ayrı bir grup** verir. Belirsiz kart, kendi tam kodu o okumayla da okunuyorsa grupta "Olası" olarak görünür (sahip kararları S3 ve 2026-12-06).
- **Katman içi sıra:** stok katmanı (seçili lokasyonda stoklu → başka lokasyonda stoklu → stoksuz), aktif olan, yazılan marka (S4), eşdeğerlik ayrıntısı, kod. Katman başına en çok 1000 aday tutulur (metin grubu 50). Kesim **stoksuz sıraya göre** yapılır (yığınla ilk N). Stok yalnız tutulan adayları yeniden sıralar, böylece stok çağrısı en çok 1000 kartlıktır.

## Considered Options

- **SQL'de katmanlı sorgu (LIKE ve anahtar indeksleri):** Yönetim listesi `GET /api/products?q=` böyle kalır (6204 için ~290 ms). Yazdıkça arama, tamamlama, iki okuma ve stok sırası için her tuşta birden çok sorgu gerekirdi; reddedildi.
- **Tam metin/benzerlik araması:** ADR 0002'de reddedildi. Eşdeğerlik anahtarı tam eşleşme ister.
- **Stoku dizinde tutmak:** Her stok hareketi dizine olay yayınlamalı, birden çok örnekte tutarsızlık riski stoğa da taşınırdı. Stok SQL'den ve kalıcı bakiye tablosundan okunur (ADR 0003). 1000 kart yaklaşık 28 ms sürer.
- **Dağıtık önbellek (Redis vb.):** ADR 0006 tek uygulama örneği öngörüyor. Gereksiz bileşen; reddedildi.

## Consequences

- 50.011 kartta dizin 0,23 saniyede kurulur ve ~14 MB yer tutar. Karışık sorgu setinde sunucu p95'i 38 ms, HTTP p95'i 48 ms. En ağır sorgu ("rulman skf", 50.002 metin adayı) sunucuda 57 ms sürer. Bir kart 1,1 ms'de, 500 kart 9,5 ms'de yenilenir (`SearchBenchmark`).
- **Tek örnek varsayımı:** İki uygulama örneği çalışırsa dizinler birbirinin kayıtlarını görmez. Fark en geç beş dakikada sürüklenme denetimiyle onarılır. Yatay ölçek gerekirse olay yayını süreç dışına taşınmalıdır. Stok dizinde olmadığı için stok bundan etkilenmez.
- Toplu yazan her yol (13'ün Excel içe aktarımı) kartları `ProductWriter` üzerinden yazmalı ya da bitince `ReferenceDataChanged`/`RebuildAsync()` çağırmalıdır. Doğrudan SQL ile yazılan veri ancak sürüklenme denetimiyle görünür.
- Bellek kart sayısıyla doğrusal büyür; 150 MB hedefinin çok altında.
