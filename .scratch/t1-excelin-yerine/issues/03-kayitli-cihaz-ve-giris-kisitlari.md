# 03 – Kayıtlı cihaz ve giriş kısıtları

Status: needs-triage
Blocked by: 01, 02

## Kapsam

- Yeni cihaz ilk girişte "onay bekliyor" kaydı ve imzalı, HttpOnly bir cihaz çerezi alır.
- Yönetici Cihazlar ekranından onaylar; türünü (Telefon / Bilgisayar), opsiyonel lokasyonunu ve izinli kullanıcılarını seçer; istediğinde iptal eder.
- İsteğin kanalı cihaz kaydından okunur; onaysız cihazda yalnızca giriş ve "onay bekleniyor" ekranı çalışır.
- Kullanıcı bazında giriş kısıtları: sadece kayıtlı cihaz, sadece işyeri ağı (lokasyon IP listesi).
- Kurulumdaki ilk yönetici cihazı otomatik onaylanır.
- Onay bekleyen cihaz yöneticinin bildirimlerine düşer.

## Kabul ölçütleri

- Onaysız cihaz `/api/*` uçlarına (giriş hariç) erişemez.
- Tarayıcının user-agent'ını değiştirmek kanalı değiştirmez.
- İptal edilen cihazın açık oturumu bir sonraki istekte düşer.
- iPhone'da Safari ve ana ekrana eklenen uygulama ayrı cihaz olarak kaydedilir (manuel test).

## Bağlam

ADR 0004 · GLOSSARY: Kayıtlı Cihaz, Kanal
