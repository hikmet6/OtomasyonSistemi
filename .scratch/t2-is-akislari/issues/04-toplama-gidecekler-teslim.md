# 04 – Toplama listesi, Gidecekler ve teslim

Status: needs-triage
Blocked by: 03

## Kapsam

- Siparişten toplama listesi: raf, parti, muhafaza, miktar önerisi (akıllı seçim); çalışan değiştirir. Telefon ve A4.
- Toplanan mal Gidecekler'e siparişe bağlı girer.
- Gidecekler & Teslim ekranı: kısmi teslim; teslim edilen miktar satış olarak düşer.
- Her teslim (kısmi olan da) numaralı bir teslim fişidir; "teslim alan" adı isteğe bağlı.
- Toplanmamış sipariş tezgahta raf seçilerek doğrudan teslim edilebilir.
- Toplama listesi 06 ve 08'in de kullanacağı biçimde kurulur (kaynağı herhangi bir belge).

## Kabul ölçütleri

- Öneriden farklı raf/miktar toplanabilir ve kayıtta görünür.
- Toplanan miktar tahsisten düşer; Satılabilir iki kez azalmaz.
- Kısmi teslimden sonra kalan Gidecekler'de siparişe bağlı durur.
- Teslim müşteriyle kaydedilir ve ters hareketle geri alınabilir.
- Her teslimin ayrı fiş numarası vardır; teslim alan boş bırakılabilir.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S11 (sahip): her teslim numaralı fiş; "teslim alan" isteğe bağlı.
- S12: tezgah satışı toplama listesi istemez, bugünkü gibi doğrudan.
- S13: sipariş toplanmadan tezgahta tek adımda (raf seçilerek) teslim edilebilir.
- Çelişki 3: toplama listesi sipariş, transfer ve depodan getir içindir; anlık çıkışlar doğrudan kalır.

## Comments

**2026-12-22 — 02'den devir.** Raflama ayrı tablodadır (`PutawayLists`, `PutawayListLines`); toplama listesi kendi tablolarını açar, ortaklaştırma ihtiyacı bu işte değerlendirilir.

**2026-12-22 — 03'ten devir (ADR 0016).**
- Sipariş'in raftan doğrudan teslimi (S13) bu iştedir; o zamana kadar Ayrılanlar'da malı olmayan Sipariş teslim edilemez.
- Fiyatı miktar eklemeden tek başına düzeltme bu işe bırakıldı.
- Toplama ve teslim sipariş belgesiyle yazılır: kendi malını raftan alan hareket kendi tahsisini tüketir, ek iş gerekmez. Gidecekler'deki belge bakiyesi "belge alanındaki" sayılır.
- Raftan doğrudan teslim geri alınınca tahsisin geri yazılıp yazılmayacağı burada kararlaştırılır (bugünkü motorda miktar bekleyene döner).
