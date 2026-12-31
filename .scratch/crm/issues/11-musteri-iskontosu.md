# 11 – Teklifte müşteriye özel iskonto

Status: ready-for-agent
Blocked by: 04

## Kapsam

- Teklif satırına liste fiyatı olan bir kart konunca müşterinin iskontosu kendiliğinden gelir; satırda görünür ve değiştirilebilir.
- Müşteri başına bir genel yüzde; isteğe bağlı marka ya da kategori istisnaları. Sıra: marka istisnası, sonra kartın kategorisi (yoksa en yakın üst kategori), sonra genel yüzde.
- Satırda yüzdenin nereden geldiği görünür (ör. "Marka: SKF"); PDF'e yazılmaz.

## Kabul ölçütleri

- [ ] Genel %10, SKF %5 iken SKF kartı %5, öbürleri %10 alır; marka ile kategori çakışınca marka kazanır.
- [ ] Alt kategori kendi istisnasını, yoksa en yakın üst kategorininkini alır; %0 istisna iskontosuz demektir.
- [ ] Elle değiştirilen yüzde, müşteri ya da kural değişince korunur.
- [ ] Liste fiyatı olmayan karta iskonto gelmez.
- [ ] Kuralı yalnız `Crm.Discounts.Manage` izni olan görür ve değiştirir.

## Kararlar

- Sahip (2027-01-01): "Teklif fiyatı: müşteriye özel iskonto otomatik gelmesi eklensin."
- S72, sahip (2027-01-01): "S72- Önerdiğin gibi evet." Kabul edilen öneri: müşteri başına genel yüzde, isteğe bağlı marka ya da kategori istisnası, en özeli geçerli.
