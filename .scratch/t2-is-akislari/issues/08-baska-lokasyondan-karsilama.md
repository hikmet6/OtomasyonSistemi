# 08 – Başka lokasyondan karşılama ve depodan getir

Status: ready-for-human
Blocked by: 04, 06

## Kapsam

- Sipariş kalemi başka lokasyondan karşılanır: bağlı transfer, mal teslim lokasyonunun Gidecekler alanına girer.
- Tezgahta "Depodan getir": müşteri zorunlu (tanınmayan için "Perakende" carisi); satışa bağlı acil sipariş ve depo toplama listesi → Yoldaki → mağazada tek adımda "Teslim Et".
- Stok ekranlarındaki "sonraki sürümde" yazısının yerini bu düğmeler alır.

## Kabul ölçütleri

- [x] Depodan getirilen mal mağazada raflanmadan teslim edilir ve satış bir kez yazılır. (`OrderFetchReceiptTests.Goods_go_to_the_orders_Gidecekler_and_are_sold_once`, `CounterFetchTests.The_goods_are_taken_over_and_given_once_each`, `TakeOverAndDeliverScreenTests.One_press_takes_over_and_gives_what_is_the_orders`)
- [x] Bağlı transferdeki mal başka müşteriye verilemez; toplanmadan önce yalnız tahsisi aşma izniyle. (`OrderFetchAllocationTests`: `A_sale_at_the_source_is_refused_naming_the_transfer`, `Another_picking_cannot_take_it`, `Override_needs_its_permission`, `Picked_and_travelling_goods_move_only_by_their_document`)
- [x] Müşteri vazgeçerse mal kaybolmaz. (`OrderFetchUnhappyTests`: `Cancel_before_picking_closes_the_transfer`, `After_picking_nothing_leaves_and_the_return_closes_it`, `On_the_way_it_lands_in_Gelenler`, `After_arrival_it_goes_back_to_a_shelf`) "Rafa geri alınacaklar" listesi 09'undur; bugün mal depoda uyarıyla bekler ya da mağazanın Gelenler'ine girer.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S19: "Depodan getir"de müşteri zorunlu; tanınmayan için "Perakende" carisi.

## Comments

**2026-12-22 — 03'ten devir (ADR 0016).** Satıra kaynak lokasyon kolonu bu iştedir. `ProductAllocations` zaten lokasyon bazlıdır; bugün sipariş yalnız kendi lokasyonunda tahsis eder.

**2026-12-27 — 04'ten devir (ADR 0017, 0018).** Listenin lokasyonu kaynak belgeden gelir; bağlı transfer kaynak belgedir.

**2026-12-28 — 05'ten devir (ADR 0019).** Liste kaynağı `PickSources`'a eklenince "Bulunamadı", sayım görevi ve öneri sırası kendiliğinden çalışır; kaynak türüne bağlı bir şey yazılmadı.

**2026-12-28 — 06'dan devir (ADR 0020).** Teslim alma (tür 21) bugün yalnız hedefin Gelenler'ine indirir; siparişe bağlı transferde hedef Gidecekler ve belgenin siparişe dönmesi için motor kuralı bu işte yazılır. Siparişe bağlı malın başka müşteriye verilmemesi de buradadır. Siparişe bağlı transfer, "Depodan getir", acil öncelik ve hedefin istek açması 06'da yapılmadı.

**2026-12-28 — 07'den devir.** Hedefin istek açması ve "Depodan getir" kaynak lokasyonda boşta miktarı için "Gönderende boşta" hesabını kullanabilir: `ReplenishmentService.FreeAsync` (bugün `private`; Satılabilir − Hazırlanıyor transferlerin `TransferRules.Unpicked` toplamı). Sipariş karşılama, hedeften istek ve depodan getir 07'de yapılmadı.

**2026-12-29 — 08a yapıldı (ADR 0021; commit 0e4faa4..502c356).**
- Bağlı transfer: sipariş ayrıntısında "Depodan getir" ve "İsteği geri çek"; açışta kaynakta tahsis; her sipariş için ayrı `TR-` ve `SF-` (S32: a).
- "Teslim al" siparişin beklediği kadarını Gidecekler'e, kalanını Gelenler'e indirir; teslim var olan "Teslim et" ile.
- İptal, azaltma, depo iptali, rafa geri alma, eksik ve fazla mal yolları; ikmal ve Min Altı / Maks Üstü bağlı malı mağazanın saymaz.
- Sipariş, transfer ve toplama ekranları; acil olanlar üstte; canlı yenileme. Sevk fişinde `MS-`; Excel'de "Sipariş no" ve Gidecekler'de "Depodan gelen".
- Göç `AddOrderTransfers` (geri dönüş 50007 ile reddedilir; sıradaki boş numara 50008); `OrderEventKind` 11-13.
- Satıra kaynak lokasyon kolonu eklenmedi; bağ transferdedir (03'ten devir böyle kapandı).
- Depodan isteyecek satış personeline depoda **Görüntüle** erişimi verilmelidir (sahibine not).
- Bilinen: `/toplama` tablosu 1024 px'de yerinden geniştir; T2-08'den önce de öyleydi.
- Kabul edilen sonuçlar ADR 0021'dedir.

**2026-12-29 — 08b yapıldı (ADR 0021 "Tezgah"; commit beff159..cf00b9a).**
- "Perakende" carisi; `/depodan-getir` ve ona Stok Çıkış ile ürün penceresinden giden düğmeler; toplama listesinin kendiliğinden açılması; "Teslim al ve teslim et".
- Aynı turda 08a düzeltmeleri: teslim edilmiş siparişte "İsteği geri çek" ve depoda uyarı; iptal edilmiş siparişin toplanmış malı ikmalde sayılmaz.
- Tam `dotnet test` (cf00b9a): 4613 test, 4601 geçti, 0 kaldı, 12 atlandı.
- Tarayıcıda denendi (08a: 502c356; 08b: b8691b6): Stok Çıkış ve ürün penceresinden form; Perakende (var olan veritabanında açıldı, pasifken düğme yok); depoda canlı "Acil" liste; tek basışta 3'ün 2'si; sipariş, teslim alma ve teslimde kayıp yanıt (her belgeden bir tane); iki araç; hazır mal; istekten vazgeçme; dört aşamada iptal; satışın reddi; 375 ve 1024 px; depoda işlem hakkı olmayan satıcının depo işlemlerinde 403 alması; depoda Görüntüle yokken düğmenin görünmemesi ve isteğin 403 alması. Düzeltme turlarından sonra ab69909 ve cf00b9a'da yeniden denendi: eksik kalanı depodan isteme, siparişin aldığından fazla gelen mal, reddedilen ve yanıtı kaybolan teslim, yanıt beklerken sayfadan ayrılma.
- **Denenmedi:** gerçek yazıcı, gerçek telefon, gerçek ekran okuyucu.
