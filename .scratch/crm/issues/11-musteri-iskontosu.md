# 11 – Teklifte müşteriye özel iskonto

Status: resolved
Blocked by: 04

## Kapsam

- Teklif satırına kart konunca müşterinin iskontosu kendiliğinden gelir; kartın liste fiyatı yoksa fiyat yazıldığı anda gelir. Satırda görünür ve değiştirilebilir.
- Müşteri başına bir genel yüzde; isteğe bağlı marka ya da kategori istisnaları. Sıra: marka istisnası, sonra kartın kategorisi (yoksa en yakın üst kategori), sonra genel yüzde.
- Satırda yüzdenin nereden geldiği görünür (ör. "Marka: SKF"); PDF'e yazılmaz.

## Kabul ölçütleri

- [x] Genel %10, SKF %5 iken SKF kartı %5, öbürleri %10 alır; marka ile kategori çakışınca marka kazanır.
- [x] Alt kategori kendi istisnasını, yoksa en yakın üst kategorininkini alır; %0 istisna iskontosuz demektir.
- [x] Elle değiştirilen yüzde, müşteri ya da kural değişince korunur.
- [x] Liste fiyatı olmayan kartta iskonto bekler; liste fiyatı yazılınca kaynağıyla gelir (taslak kaydedilip yeniden açılsa da). Elle yazılan net fiyat ya da yüzde değişmez, serbest satıra iskonto gelmez.
- [x] Kuralı yalnız `Crm.Discounts.Manage` izni olan görür ve değiştirir.

## Kararlar

- Sahip (2027-01-01): "Teklif fiyatı: müşteriye özel iskonto otomatik gelmesi eklensin."
- S72, sahip (2027-01-01): "S72- Önerdiğin gibi evet." Kabul edilen öneri: müşteri başına genel yüzde, isteğe bağlı marka ya da kategori istisnası, en özeli geçerli.
