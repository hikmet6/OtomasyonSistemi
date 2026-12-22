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
