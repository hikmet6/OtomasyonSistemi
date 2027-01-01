# 03 – Sekme ve yazdırma denemesi

Status: resolved
Blocked by: yok

## Kapsam

- Küçük bir deneme programı.
- Birden çok `BlazorWebView` ile sekme: gizli sekme nasıl tutulur. .NET 10'da açık hata kayıtları vardır (`arastirma-calisma-ortami.md` §5).
- Pencere sormadan yazdırma: HTML kâğıt sayfaları ve teklif PDF'i için yöntem.
- Geçici sanal yazıcı yalnız sahip S92'ye evet derse eklenir ve sonra kaldırılır.

## Kabul ölçütleri

- [x] Bulgular ölçümleriyle `BULGULAR.md`'ye yazılır.
- [x] `../spec.md`'nin Sekmeler bölümüne gizli sekmenin nasıl tutulacağı yazılır.
- [x] `../spec.md`'nin Yazdırma bölümüne yazdırma yöntemi yazılır.
- [x] Bu bilgisayarda denenemeyenler (Windows 10, Epson L3250) ayrıca yazılır.

## Answer

- Sekme başına bir web view modeli tutuyor; hazır `BlazorWebView` yerine kendi host'umuz yazılır. Karar: ADR 0036.
- Pencere sormadan yazdırma HTML sayfasında da hazır PDF'te de `PrintAsync` iledir. Karar: ADR 0037.
- Ölçümler: `../olcum-sekme-ve-yazdirma.md` (ölçütteki `BULGULAR.md` budur). Denenmeyenler aynı dosyanın 5. bölümündedir (Windows 10, Epson L3250 dahil).
- Deneme yazıcısı, bağlantı noktası ve klasörü sonraki yazdırma denemeleri için duruyor; iş bitince kaldırılır (`../sorular.md` S92).
