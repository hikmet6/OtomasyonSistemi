# 11 – Stok işlemleri ve basit ayırma

Status: needs-triage
Blocked by: 04, 10

## Kapsam

- Stok Giriş (alım ya da düzeltme): tedarikçi, opsiyonel alış fiyatı, muhafaza (varsayılan Kutulu).
- Stok Çıkış: Sat / Müşteri için ayır / Fire / İç kullanım. Müşteri adı yazdıkça cari listesi açılır; birim fiyat + döviz opsiyoneldir; yetkisi olana bu müşteriye son satış fiyatı gösterilir.
- Basit ayırma: "Müşteri için ayır" bir Ayırma açar ve malı Ayrılanlar'a taşır; Ayrılanlar listesinden teslim edilir (satış) ya da iptal edilip rafa geri alınır. Sipariş türü ve toplama T2'de.
- Raf Taşı, Raf Düzelt (gerekçe: yanlış raf), Muhafaza Değiştir, Hasarlıya Al; gerekçe listesi.
- Telefonda hızlı akış: raf QR → ürün → adet.

## Kabul ölçütleri

- Ayrılan miktar satılabilir stoktan düşer ve Ayrılanlar'da müşteriye bağlı görünür.
- Satış çıkışı müşteriyle birlikte kaydedilir ve satış raporlarına girer.
- Satış fiyatı ve maliyet alanları ilgili izni olmayanlara görünmez.
- Ayırmanın süresi dolunca kendiliğinden düşmez; uyarı verilir.

## Bağlam

GLOSSARY: Ayırma, Ayrılanlar, Hasarlı, Muhafaza Durumu, Cari
