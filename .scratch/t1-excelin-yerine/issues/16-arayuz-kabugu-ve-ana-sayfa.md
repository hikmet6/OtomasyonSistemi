# 16 – Arayüz kabuğu ve ana sayfa

Status: needs-triage
Blocked by: 02

## Kapsam

- MudBlazor ile kabuk (Otomasyon.Web.Ui içinde): üst çubukta global arama + kamera, lokasyon seçici, bildirim zili, kullanıcı menüsü.
- DIA'dan uyarlanmış ana sayfa: yetkiye ve kanala göre süzülen kutucuk grupları (Stok, Depo İşlemleri, Müşteri, Tanımlar/Sistem); Favori Ekranlar ve Favori Raporlar panelleri (yıldızla eklenir).
- Mobilde alt çubuk (Ara / Tara / Görevler / Menü) ve tek "Tara" butonu (zxing-wasm; raf QR'ı → raf içeriği, barkod veya iç kod → ürün).
- Her belge türü için Liste / Ayrıntılı Liste kalıbı.
- Türkçe kültür (tarih, sayı biçimi) ve PWA kurulumu.
- Sayfa açıkken bir API çağrısı 401 alırsa (oturum süresi doldu, kullanıcı pasife alındı, şifresi sıfırlandı) istemci girişe yönlenir. 01, girişe yönlendirmeyi yalnızca sayfa açılırken yapıyor; bu, API çağıran ilk sayfayla birlikte bir HttpClient işleyicisiyle eklenir.

## Kabul ölçütleri

- Yetkisi olmayan kutucuk görünmez; telefonda yalnızca Telefon kanalındaki izinler dikkate alınır.
- iPhone'da kamerayla tarama HTTPS üzerinde çalışır (manuel test; geliştirmede geçici HTTPS tüneli).

## Bağlam

ADR 0004 · GLOSSARY: Kanal
