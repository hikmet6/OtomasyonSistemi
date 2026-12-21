# 03 – Müşteri siparişi ve tahsis

Status: needs-triage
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

- Tahsisli miktar izinsiz satışta, ayırmada ve transferde kullanılamaz.
- Eşzamanlı iki sipariş aynı malı izinsiz iki kez tahsis edemez.
- İptal ya da satır azaltma tahsisi bırakır.
- Stoğu yetmeyen sipariş kaydedilir; yalnız eldeki kadarı tahsis edilir, kalanı "bekleyen" görünür ve Satılabilir eksiye düşmez.
- Bekleyen ürün stoğa girince uyarı çıkar.
- Ayırmadan dönüşen siparişte mal ve geçmiş kaybolmaz.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S7 (sahip): tek belge, tek yeni seri `MS-000001`; eski `AYR-` numaraları kalır.
- S8 (sahip): elde olmayan ürüne sipariş alınır; eksik "bekleyen" durur, mal gelince uyarı.
- S9: tahsisi aşma yalnız Şube Sorumlusu ve Yönetici.
- S10: isteğe bağlı teslim tarihi; geçince uyarı.
- Çelişki 5: tek belgeye geçilir, ADR 0009 güncellenir; kayıtlı belge türü sayıları korunur.
