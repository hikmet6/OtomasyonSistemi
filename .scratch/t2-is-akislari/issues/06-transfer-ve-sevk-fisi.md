# 06 – Transfer ve sevk fişi

Status: ready-for-human
Blocked by: 02, 04

## Kapsam

- Transfer belgesi: Hazırlanıyor → Yolda → Teslim alındı (kısmi olabilir); kaynak lokasyonda toplama listesi.
- Yoldaki'ye geçiş, hedefte "Teslim al" → Gelenler → raflama.
- Gelenler'den "Depoya gönder"; toplanan her transfer malı araç kalkana kadar Gidecekler'de transfere bağlı bekler, "Araç çıktı" ile yola geçer.
- Yoldaki mal teslim alınana kadar gönderen lokasyonun sayılır; belgeyi iki taraf da görür.
- Teslim almada fark uyuşmazlık açar. Eksik miktar yolda görünmeye devam eder; sorumlu karar verir: bulundu, gönderende kalmış (rafa döner) ya da kayıp (stoktan düşer). Sevk fişi çıktısı.
- T1-15 devri: hareket iki lokasyona dokunur; raporlarda taraf başına lokasyon ve iki taraflı görünürlük. "Bir işlem tek lokasyon" kuralının yeni hali için ADR (Çelişki 8).

## Kabul ölçütleri

- [x] Parti (giriş tarihi, tedarikçi, maliyet) lokasyon değişirken korunur.
- [x] Yoldaki mal satılabilir sayılmaz; iki lokasyonun toplamı transfer boyunca tutar.
- [x] Yalnız bir lokasyona erişimi olan kullanıcı kendi tarafını görür, öteki tarafın fazlasını görmez.
- [x] Eksik teslim alınan mal sorumlu karar verene kadar Yoldaki'de görünür; üç karardan her biri izli bir kayıt bırakır.
- [x] Raporlarda Yoldaki mal gönderen lokasyonda sayılır.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S15 (sahip): Yoldaki mal teslim alınana kadar gönderenindir; belgeyi iki taraf görür.
- S16 (sahip): eksik mal yolda görünür; sorumlu karar verir: bulundu / gönderende kalmış / kayıp.
- S17: her transfer Gidecekler'den geçer, "Araç çıktı" ile yola girer (Çelişki 4).
- Çelişki 8: lokasyonlar arası hareket ADR ile çözülür.

## Comments

**2026-12-22 — 01'den devir.**
- "Depoya gönder" Gelenler'deki maldan yapılır; **Tutulan mal** (Hasarlı'da mal kabule bağlı) transfer edilemez.
- Parti lokasyon değiştirirken korunur; maliyet partinin geçerli maliyetidir (ADR 0015).
- Fiyat düzeltmesinde lokasyon erişimi, partiyi `FromBinId` boş satırlarla stoğa sokan hareketlerin lokasyonlarından hesaplanır (bir çıkışın ters hareketi de sayılır). Transfer iki lokasyona dokunduğunda bu kural yeniden gözden geçirilir.

**2026-12-22 — 02'den devir.**
- "Depoya gönder" düğmesi Gelenler/raflama ekranlarına bağlanacak.
- Transferden Gelenler'e inen mal ek iş olmadan raflama listesine girer (kaynak transfer belgesi olabilir).

**2026-12-22 — 03'ten devir (ADR 0016).** Sipariş belgesi olmayan bir transfer çıkışı tahsisi aşamaz (tanınmayan yeni hareket türü reddedilir); aşma izni aynıdır, formu `OverrideAllocation` taşımalıdır. Kabul ölçütünün "transferde" kısmı (issue 03) burada denenir.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- Toplama listesi aynı tablolarla açılır (`SourceDocumentKind` = transfer, `PickSources`'a yeni kaynak); toplama, transfer belgesiyle `Pick` hareketidir. Transfer tahsisi aşamaz (politika hazır).
- Gidecekler'den rafa dönüş (`Unreserve`, kaynak Gidecekler) transfer için de kullanılabilir. "Araç çıktı" yeni hareket türü ister.

**2026-12-28 — 05'ten devir (ADR 0019).** Liste kaynağı `PickSources`'a eklenince "Bulunamadı", sayım görevi ve öneri sırası kendiliğinden çalışır; kaynak türüne bağlı bir şey yazılmadı. Bulunamayanlar'daki "Sipariş no" sütunu kaynak belgenin kodunu taşımalıdır.

**2026-12-28 — yapılan (ADR 0020; commit 1edcf36..98a301d).**
- Transfer belgesi (`TR-`): açma, kaynakta toplama listesi, Gidecekler, "Araç çıktı" + sevk fişi (`SF-`) çıktısı, hedefte "Teslim al" (tam ya da kısmi) → Gelenler → raflama; iptal ve "Rafa geri al".
- Yolda eksik kalan: bulundu (yeniden teslim alma), gönderende kalmış (rafa ya da Gelenler'e), kayıp (gerekçeyle). Fazla mal: bildir, "Sevke ekle" ya da "Reddet".
- "Depoya gönder" (raflama ve yeni transfer ekranı); tek mal kabulün listesinden yalnız o kabulün malı gider; tahsisli malda aşma izni ister, Hasarlı'da tutulan mal gönderilemez.
- Hareket türleri 20-23 ve `ToBranchId`; Hareket Geçmişi teslim almayı iki tarafa gösterir. Maliyet erişimi partiyi teslim alan lokasyonu da sayar.
- Ekranlar `/transferler` (`durum=toplanacak` / `arac-bekleyen` / `gelecek` / `fark`; yön `yon=giden|gelen`), Gidecekler'de "Transferler" bölümü, dört Bekleyen İşler sayacı, Excel.
- İzinler `Inventory.Transfers.View/Create/Receive/Resolve/Export`.
- Sayı kutuları: "1.5" 1,5, "1.500" 1500 okunur; kur ve ölçü kutularında tek nokta ondalıktır; okunamayan kutu varken kayıt yapılmaz.

**İncelemede kararlaşanlar.**
- "Eksik var" sunucuda tek kuraldır; K6'nın sözünden ayrılır (ADR 0020).
- Yanıtı kaybolan "Depoya gönder"den vazgeçilince sayfa uyarır, Gelenler'i yeniden okur ve gönderileni temizler.
- Excel başlığı "Teslim alan lokasyon"dur.
- "Araç çıktı" Gidecekler'deki malın tümünü gönderir; eksik toplanmışsa onay ister. Teslim alma geri alınmaz (hedefte sayım ya da ters transfer). Açılmış transferin satırı değiştirilmez (iptal edip yeniden açılır).
- "Gelecek transfer", son teslim almadan sonra fazla mal eklenen transferi de sayar. Bekleyen İşler yalnız İşlem erişimi olan lokasyonları sayar.
- Kabul edilen sonuçlar (geri gelen malın eski mal kabulü, eski listenin geri alınması, maliyetin okunması) ADR 0020'dedir.

**Sahipte kalan kontroller:** bir sevk fişinin gerçek yazıcıda basılması (öbür yazıcı kontrolleriyle).
