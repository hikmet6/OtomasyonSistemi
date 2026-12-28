# 06 – Transfer ve sevk fişi

Status: needs-triage
Blocked by: 02, 04

## Kapsam

- Transfer belgesi: Hazırlanıyor → Yolda → Teslim alındı (kısmi olabilir); kaynak lokasyonda toplama listesi.
- Yoldaki'ye geçiş, hedefte "Teslim al" → Gelenler → raflama.
- Gelenler'den "Depoya gönder"; toplanan her transfer malı araç kalkana kadar Gidecekler'de transfere bağlı bekler, "Araç çıktı" ile yola geçer.
- Yoldaki mal teslim alınana kadar gönderen lokasyonun sayılır; belgeyi iki taraf da görür.
- Teslim almada fark uyuşmazlık açar. Eksik miktar yolda görünmeye devam eder; sorumlu karar verir: bulundu, gönderende kalmış (rafa döner) ya da kayıp (stoktan düşer). Sevk fişi çıktısı.
- T1-15 devri: hareket iki lokasyona dokunur; raporlarda taraf başına lokasyon ve iki taraflı görünürlük. "Bir işlem tek lokasyon" kuralının yeni hali için ADR (Çelişki 8).

## Kabul ölçütleri

- Parti (giriş tarihi, tedarikçi, maliyet) lokasyon değişirken korunur.
- Yoldaki mal satılabilir sayılmaz; iki lokasyonun toplamı transfer boyunca tutar.
- Yalnız bir lokasyona erişimi olan kullanıcı kendi tarafını görür, öteki tarafın fazlasını görmez.
- Eksik teslim alınan mal sorumlu karar verene kadar Yoldaki'de görünür; üç karardan her biri izli bir kayıt bırakır.
- Raporlarda Yoldaki mal gönderen lokasyonda sayılır.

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
