# 12 – Satış hızı ve alım önerisi

Status: needs-triage
Blocked by: 06, 11

## Kapsam

- 30/90/365 günlük satış hızı. Geçmiş satış aktarımı yok.
- Alım Önerisi = aylık ortalama satış × hedef ay − eldeki stok (Çelişki 6); hedef ay kategori bazında; talep eşdeğer ürünlerde toplanır (Çelişki 7).
- Öneri son 90 güne bakar; toplam ihtiyaç bir kez gösterilir, markalar altında satışlarıyla listelenir.
- Excel'e aktarım.

## Kabul ölçütleri

- Örnek veriyle öneri elle hesapla aynı çıkar.
- Yoldaki mal yeniden alınacak gibi önerilmez.
- Ekran satış hızı ve önerinin kaç günlük veriye dayandığını yazar; geçmiş seçilen dönemden kısaysa bunu belirtir.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S24 (sahip): eski satış aktarılmaz; düzenli satış kaydı yok, geçmiş sıfırdan birikir.
- S25: son 90 gün; toplam ihtiyaç bir kez gösterilir, markalar altında satışlarıyla listelenir.
- Çelişki 6: eldeki = bütün lokasyonların satılabiliri + Yoldaki; Hasarlı, Ayrılanlar, Gidecekler sayılmaz.
- Çelişki 7: talep, aynı eşdeğerlik anahtarı ya da aynı elle grupta toplanır; koşullu eşdeğerler katılmaz.
- Sonuç (S24): canlıya geçişten sonraki ilk aylarda satış hızı ve alım önerisi zayıf olur; ekran kaç günlük veriye dayandığını yazar.

## Comments

**2026-12-22 — 03'ten devir.** Satılabilir artık tahsis düşülmüş gelir. Siparişlerde bekleyen miktarın talebe katılıp katılmayacağı bu işte kararlaştırılır.

**2026-12-28 — 06'dan devir (ADR 0020).** Eldeki = Raf + Gelenler − tahsis + Yoldaki + transfer belgesiyle Gidecekler'de duran mal. Çelişki 6'nın metni sonuncuyu saymaz; o mal da şirketindir ve yeniden alınacak gibi önerilmemelidir.

**2026-12-28 — 07'den devir.** Kartların lokasyon min/maks'ı `IProductCatalog.ListLocationLevelsAsync` ile okunur. İkmalin "Eldeki"si (`LocationHolding.OnHand`, `Inventory/Replenishment/`) tek lokasyon içindir: Satılabilir + o lokasyona gelen Yolda + İstenen; bu işin eldeki tanımından (Çelişki 6: bütün lokasyonlar, ayrıca yukarıdaki Gidecekler notu) **farklıdır**, karıştırılmaz. Gönderende boşta malı olmadığı için önerilmeyenler (`ReplenishmentList.WithoutStock`) burada satın almaya döner; eşdeğer grup toplaması da bu iştedir.

**2026-12-29 — 08'den devir (ADR 0021).** Talep hesabında siparişin tahsisli ve Bağlı miktarı ayrı şeylerdir: bağlı mal gönderende `ProductAllocations` içindedir. Bağlı transferle yolda ya da toplanmış olan mal müşterinindir ve "eldeki"ye **katılmaz**. Yukarıdaki 06 notu (Yoldaki ve transfer belgeli Gidecekler sayılır) yalnız bağsız transfer ve siparişin istemediği fazla için geçerlidir; bu işte denetlenir.

**2026-12-30 — 11'den devir (ADR 0024).**
- Talep hazırdır: `SaleQueries.DemandAsync(start, end, branchIds)` (bitiş dahil değil; kart ve temel birim başına miktar) ve ilk geçerli satışın anı `FirstSaleAtAsync(branchIds)`. Lokasyonları **çağıran** seçer. İkisi de Reporting modülünün içindedir (`Sales/SaleQueries.cs`, `SalesReportTests.The_demand_of_a_period_is_read_for_the_locations_the_caller_names`). İç kullanım ve geri alınan satış yoktur.
- Çelişki 6 eldekini ve talebi **bütün lokasyonlardan** ister. Satış raporları ise kullanıcının gördüğü lokasyonlarla sınırlıdır; öneri o sınırı kullanmaz. Bunu kimin görebileceği bu işte kararlaşır.
- Küme kuralı `Catalog.Contracts.EquivalenceBucket.Of`'tur; grup adları `IProductCatalog.GetEquivalenceGroupNamesAsync`.
- Bir kümede farklı temel birimler olabilir; miktarlar birimler arasında toplanmaz.
- Kümenin stoğu olup satışı olmayan kartları `SaleLines`'ta yoktur; stoktan bulunur. Küme için gereken alanlar (grup, ayrıştırma durumu, anahtar, kök) `reporting.StockBalances`'ta yoktur.
- Geçmiş canlıya geçişten başlar (S24).
