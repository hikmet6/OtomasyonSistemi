# 08 – Liste, Excel ve ana sayfa

Status: ready-for-agent
Blocked by: 07

## Kapsam

- `/teklifler`: Teklif No ve Rev, tarih, müşteri, konu, para birimi başına tutar, geçerlilik, durum, hazırlayan.
- Süzgeçler: metin (kod, konu, müşteri), durum çipleri (açık ve kaybedilen dahil), müşteri, tarih aralığı, kolaysa hazırlayan.
- Excel (`Crm.Quotes.Export`): aynı süzgeç, para birimi başına matrah ve genel toplam, kayıp nedeni.
- Müşteri menü grubu, ana sayfa kutucuğu, arama ve favori (`ScreenCatalog`).
- Firma Kartı'nda "Teklifler" bölümü: durum sayıları ve "Yeni teklif".

## Kabul ölçütleri

- [ ] Metin süzgeci Türkçe harflere duyarsızdır (i/İ, ı/I).
- [ ] Liste sunucuda sayfalanır, telefonda kart olur ve canlı yenilenir.
- [ ] Tutar sütununda para birimleri ayrı satırdadır ve toplanmaz.
- [ ] Excel ekrandaki süzgeçle aynı kayıtları tek snapshot'tan verir; izinsiz kullanıcı alamaz.
- [ ] `Crm.Quotes.View` olmayan kutucuğu, menüyü ve Firma Kartı bölümünü görmez.
