# 10 – Stok çekirdeği

Status: needs-triage
Blocked by: 05, 09

## Kapsam

- Muhafaza Durumları listesi ve tüketim öncelikleri: Açık(1), Açık Poşetli(2), Kendi Poşet (Açık)(3), Poşetli(4), Kendi Poşet(5), Kutulu(6), Belirtilmemiş(6); takip kategori bazında açılır.
- Parti: giriş tarihi + opsiyonel lot, tedarikçi, kaynak belge, alış fiyatı (döviz + kur). Üretim tarihi tutulmaz.
- Bakiye anahtarı (Stok Kartı, Raf/Alan, Parti, Muhafaza Durumu, bağlı belge) ve değiştirilemez hareket defteri.
- `StockPosting.Post`: tek transaction; raf ve alanlarda negatif stok yasak, sayım kilidi, tahsis ve yetki kontrolleri; bakiye kilitlenerek güncellenir.
- Akıllı seçim önerisi: işlem lokasyonu → muhafaza önceliği → giriş tarihi → raf kodu. Partisi ayırt edilemeyen çıkışta en eski parti düşülür.
- Satılabilir stok hesabı.

## Kabul ölçütleri (TDD + LocalDB entegrasyon testleri)

- Rafta olmayan miktar çıkarılamaz.
- Aynı bakiyeden eşzamanlı iki çıkış stoğu negatife düşüremez.
- Sayım kilitli raftan çıkış reddedilir.
- Açık bir ürün, daha eski tarihli kutulu üründen önce önerilir.
- Hareket satırları güncellenemez ve silinemez; düzeltme ters hareketle yapılır.
- Bir lokasyonda yalnızca Görüntüle erişimi olan kullanıcı orada stok hareketi yapamaz (02 ve 04'ten devralındı; erişim Identity.Contracts üzerinden sorulur).

## Bağlam

ADR 0003 · GLOSSARY: Muhafaza Durumu, Parti, Giriş Tarihi, Satılabilir Stok, Tahsis, Hareket

## Comments

**2026-12-02 — son incelemeden devralınanlar (05 sonrası).** (1) Stok oluşunca kartın temel birimi, ek birim katsayıları ve takip tipi (yok/lot/seri) serbestçe değişmemeli: aksi halde bakiyelerin anlamı sessizce değişir. Inventory.Contracts'a bir sorgu (ör. `IStockUsage.HasStockOrMovementsAsync`) eklenir, Catalog güncellemesi bu değişikliklerden önce sorar ve 400 döner. Hareket miktarları temel birimde saklanır. (2) `ProductInfo` sözleşmesine `CategoryId` ve kategorinin muhafaza takibi bilgisi eklenmeli (muhafaza takibi kategori bazında). (3) `IBranchAccess` tek lokasyon soruyor; stok listeleri için "kullanıcının görebildiği/işlem yapabildiği tüm lokasyonlar" tek çağrıda dönmeli. (4) Varsayılan bir sınama: hareket sırasında pasif kart reddi `IProductCatalog.IsActiveAsync` ile yapılır.

**2026-12-06 — 09'dan devralınanlar.** (1) Stok dikişi: Inventory içinde iç `IBinUsage` (`HasStockAsync`, `HasMovementsAsync`); 09 `NoBinUsage`'ı `TryAddScoped` ile kaydeder, 10 gerçek uygulamayı kaydedince (`AddScoped`/`Replace`) "stoğu olan raf pasife alınamaz" ve "geçmişi olan raf silinemez" kuralları kendiliğinden devreye girer. 09'un testleri sahte uygulamayla (`BinUsageApiFactory`) çalışıyor; gerçek bakiyeyle bir entegrasyon testi ekleyin. (2) Hareket kuralları 10'un: pasif rafa giriş yapılamaz, kapalı Ayrılanlar'a (`BinInfo.Enabled == false`) hareket reddedilir, Yoldaki etiketi yoktur. Raf bilgisi `IBinDirectory` ile okunur. (3) `IBranchAccess.ListAsync(userId)` yapıldı (yönetici her lokasyonda İşlem; pasif kullanıcı boş liste). (4) "Eşitlikte raf kodu" sıralaması için `Bin.SortKey` var (BIN2 harmanlama); bellekte `NaturalCode.Compare`.

**2026-12-07 — 09 inceleme düzeltmeleri.** `IBinDirectory` alan sorulduğunda (`FindByCodeAsync` alan koduyla, `ListAsync` alan türleriyle ya da türsüz) lokasyonun eksik alanlarını önce tamamlar. Kanca başarısız olmuş bir lokasyonda da Gelenler'e giriş alanı bulur; ayrıca `EnsureAsync` çağırmak gerekmez.
