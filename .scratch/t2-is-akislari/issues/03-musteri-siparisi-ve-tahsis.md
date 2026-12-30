# 03 – Müşteri siparişi ve tahsis

Status: ready-for-human
Blocked by: T1-11

## Kapsam

- Müşteri Siparişi: tür Ayırma / Sipariş, öncelik Normal / Acil, teslim lokasyonu, satırda isteğe bağlı fiyat.
- Ayırma ve sipariş tek belgedir; yeni belgeler tek seriden numaralanır (ör. `MS-000001`), ayırma siparişe dönünce numarası değişmez, eski `AYR-` numaraları olduğu gibi kalır.
- Elde olmayan ürün için de sipariş alınır: satırın eksik kalan miktarı "bekleyen" durur, mal gelince uyarı verilir.
- İsteğe bağlı teslim tarihi; geçince uyarı.
- T1'in `AYR-` ince ayırması bu belgeye evrilir: mevcut ayırmalar çalışmaya devam eder; "siparişe dönüştür" tek tık, ayırma doğrudan da teslim edilebilir (ADR 0009 güncellenir).
- Sipariş satırı tahsis yazar; Satılabilir = Raflar + Gelenler − toplanmamış tahsis. `Inventory.Allocation.Override` ile aşılır (yalnız Şube Sorumlusu ve Yönetici).
- Arama, Raf Sorgula ve Stok Durumu tahsisi gösterir.

## Kabul ölçütleri

- [x] Tahsisli miktar izinsiz satışta, ayırmada ve transferde kullanılamaz.
- [x] Eşzamanlı iki sipariş aynı malı izinsiz iki kez tahsis edemez.
- [x] İptal ya da satır azaltma tahsisi bırakır.
- [x] Stoğu yetmeyen sipariş kaydedilir; yalnız eldeki kadarı tahsis edilir, kalanı "bekleyen" görünür ve Satılabilir eksiye düşmez.
- [x] Bekleyen ürün stoğa girince uyarı çıkar.
- [x] Ayırmadan dönüşen siparişte mal ve geçmiş kaybolmaz.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S7 (sahip): tek belge, tek yeni seri `MS-000001`; eski `AYR-` numaraları kalır.
- S8 (sahip): elde olmayan ürüne sipariş alınır; eksik "bekleyen" durur, mal gelince uyarı.
- S9: tahsisi aşma yalnız Şube Sorumlusu ve Yönetici.
- S10: isteğe bağlı teslim tarihi; geçince uyarı.
- Çelişki 5: tek belgeye geçilir, ADR 0009 güncellenir; kayıtlı belge türü sayıları korunur.

## Comments

**2026-12-27 — 03 uygulandı.** Kod `0c13249..09a5ff0` (uygulama ve düzeltme turu), son rötuş `09a5ff0..7d08554`. Testler (`7d08554`): 3295 toplam, 3283 geçer, 12 atlandı, 0 başarısız. Tarayıcı kabulü (brief F-1…F-10) `09a5ff0` üzerinde iki cihazla yapıldı, rötuş `7d08554` üzerinde yeniden bakıldı; Satış hesabıyla Hızlı İşlem ve tahsisli maldan Fire tarayıcıda denenmedi. Karar kaydı: ADR 0016; terimler `GLOSSARY.md`. Göçler: Inventory `AddCustomerOrders`, Reporting `AddCustomerOrderViews`.

- **İlk ölçüt işaretsiz:** satış, iç kullanım ve ayırma reddedilir; transfer henüz yoktur. Motor tanımadığı her yeni çıkış türünü reddeder; transfer 06'da denenir.
- **Ekranlar.** `/siparisler`, `/siparisler/yeni`, `/siparisler/{id}` (eski `/ayrilanlar` adresleri çalışır); stok ekranlarında "tahsisli" ve aşma onayı; mal kabulde bekleyen sipariş şeridi; Bekleyen İşler'de iki yeni sayaç.
- **Kapsam metninden farklar.** Satılabilir formülündeki "toplanmamış tahsis" bugün tahsisin tamamıdır (toplama 04'te). "İptal" yalnız Siparişte belge iptalidir; Ayırma rafa geri alınarak kapanır.
- **Bırakılanlar.**
  - Ayrılanlar'da malı olmayan Sipariş teslim edilemez (04).
  - Fiyat, miktar eklemeden tek başına düzeltilemez (04).
  - Uyarı yazısının kutudan çıkınca kaybolması T2-03 formlarında düzeltildi; Stok Giriş, Stok Çıkış, mal kabul satırı, alış fiyatı ve raflama formlarındaki 12 kutuda aynı düzeltme (`FieldMessage.Keep`) yapılmadı.
  - İptalin geri alınması siparişi açar ama bırakılan tahsis geri gelmez; bekler.
- **Dikkat.** `AddCustomerOrders` itilmeden önce yerinde değiştirildi; önceki halini uygulamış bir veritabanı geri yüklenip yeniden göçürülmeli.

**2026-12-30 — ilk ölçüt işaretlendi** (yukarıdaki "transfer henüz yoktur" notu artık geçerli değil). Testler:
- Satış ve ayırma: `AllocationEngineTests.What_is_a_choice_takes_the_free_goods_and_is_refused_past_them` (`Sale`, `Reserve`) ve `The_forms_answer_with_the_orders_and_let_only_the_permitted_go_on` (izinsiz aşmaya 403).
- Transfer: `TransferPickingTests.Goods_allocated_to_an_order_are_refused_without_the_override_and_taken_from_the_order_with_it`, `TransferIncomingTests.Allocated_goods_go_on_only_past_the_orders_and_with_the_permission`.
