# 13 – Excel içe ve dışa aktarım

Status: needs-triage
Blocked by: 04, 05, 07, 09

## Kapsam

- Tüm listelerde Excel'e aktar (ClosedXML; özellik bazında `*.Export` izni).
- Ortak içe aktarım akışı: şablon indir → doldur → yükle → deneme modunda satır bazında hata raporu → onayla yaz (`*.Import` izni).
- Şablonlar: ürün kartları; ana kodlar ve ölçüler; ek kod sözlüğü; sınıf ilişkileri; ana kod eşleri; kart istisnaları ve eşdeğer grupları; kayış profilleri; raflar; cariler; min/maks.

## Kabul ölçütleri

- Deneme modu veritabanına hiçbir şey yazmaz.
- Hatalı satırlar satır numarası ve nedeniyle raporlanır; hatası olan bir dosyadan hiçbir satır yazılmaz.
- 50.000 satırlık ürün dosyasının içe aktarım süresi ölçülür ve kabul edilebilir bulunur.

## Bağlam

PDF/Excel kütüphaneleri: ClosedXML (MIT). QuestPDF lisans riski nedeniyle kullanılmaz.
