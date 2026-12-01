# 05 – Katalog çekirdeği

Status: needs-triage
Blocked by: 02

## Kapsam

- Kategori ağacı: kod öneki, özellik şablonu (hangi özellikler tutulur, hangileri ana kodu oluşturur, hangileri aranır), muhafaza takibi, hedef ay (varsayılan 3), eşdeğerlik modu (otomatik / elle).
- Marka; Birim ve ürün birimi katsayısı.
- Ana Kod: kanonik kod, kategori, özellik değerleri (sayısal değerler aranabilir).
- Stok Kartı: iç kod üretimi (`RLM-000123`), marka, tam kod, normalize tam kod, ad, takip tipi (yok / lot / seri), tercih edilen tedarikçi, opsiyonel liste fiyatı (dövizli), not, opsiyonel fotoğraf (sunucu diskinde), aktif/pasif; birden çok barkod ve alternatif kod.
- Lokasyon bazlı min/maks.
- Ekranlar: Ürün Kartları, Ana Kodlar, Kategoriler & Özellik Şablonları, Markalar, Birimler.

## Kabul ölçütleri

- İç kod kategori önekiyle ve çakışmasız üretilir (eşzamanlı iki kayıtta bile).
- Pasif kart aramada görünür, yeni girişe kapalıdır.
- Aynı barkod iki karta verilemez.
- Normalize: büyük harf kültürden bağımsızdır (Türkçe kültürde `i` → `I`, `İ` değil); boşluk, `-` ve `.` silinir; iki rakam arasındaki `/` ve inç kesri korunur (`62/22` ≠ `6222`).
- Liste fiyatı yalnızca satış fiyatı görme iznine (`Inventory.Price.View`) sahip olana görünür; izin bu işle kataloğa eklenir (02'den devralındı).
- Bir modül izin tanımlarken o iznin varsayılan olarak hangi başlangıç rollerine verileceğini de belirtebilir; katalog senkronu yeni izni yalnızca ilk eklendiğinde bu rollere verir (02'den devralındı).

## Bağlam

GLOSSARY: Stok Kartı, Ana Kod, Tam Kod, İç Kod, Marka
