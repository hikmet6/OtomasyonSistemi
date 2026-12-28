# 08 – Başka lokasyondan karşılama ve depodan getir

Status: needs-triage
Blocked by: 04, 06

## Kapsam

- Sipariş kalemi başka lokasyondan karşılanır: bağlı transfer, mal teslim lokasyonunun Gidecekler alanına girer.
- Tezgahta "Depodan getir": müşteri zorunlu (tanınmayan için "Perakende" carisi); satışa bağlı acil sipariş ve depo toplama listesi → Yoldaki → mağazada tek adımda "Teslim Et".
- Stok ekranlarındaki "sonraki sürümde" yazısının yerini bu düğmeler alır.

## Kabul ölçütleri

- Depodan getirilen mal mağazada raflanmadan teslim edilir ve satış bir kez yazılır.
- Bağlı transferdeki mal başka müşteriye verilemez.
- Müşteri vazgeçerse mal kaybolmaz (rafa geri alınacaklara düşer).

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S19: "Depodan getir"de müşteri zorunlu; tanınmayan için "Perakende" carisi.

## Comments

**2026-12-22 — 03'ten devir (ADR 0016).** Satıra kaynak lokasyon kolonu bu iştedir. `ProductAllocations` zaten lokasyon bazlıdır; bugün sipariş yalnız kendi lokasyonunda tahsis eder.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).** Listenin lokasyonu kaynak belgeden gelir; bağlı transfer kaynak belgedir.

**2026-12-28 — 05'ten devir (ADR 0019).** Liste kaynağı `PickSources`'a eklenince "Bulunamadı", sayım görevi ve öneri sırası kendiliğinden çalışır; kaynak türüne bağlı bir şey yazılmadı.

**2026-12-28 — 06'dan devir (ADR 0020).** Teslim alma (tür 21) bugün yalnız hedefin Gelenler'ine indirir; siparişe bağlı transferde hedef Gidecekler ve belgenin siparişe dönmesi için motor kuralı bu işte yazılır. Siparişe bağlı malın başka müşteriye verilmemesi de buradadır. Siparişe bağlı transfer, "Depodan getir", acil öncelik ve hedefin istek açması 06'da yapılmadı.

**2026-12-28 — 07'den devir.** Hedefin istek açması ve "Depodan getir" kaynak lokasyonda boşta miktarı için "Gönderende boşta" hesabını kullanabilir: `ReplenishmentService.FreeAsync` (bugün `private`; Satılabilir − Hazırlanıyor transferlerin `TransferRules.Unpicked` toplamı). Sipariş karşılama, hedeften istek ve depodan getir 07'de yapılmadı.
