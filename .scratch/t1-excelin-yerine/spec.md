# T1 – "Excel'in yerine geçsin"

## Amaç

Stok Excel'i bırakılsın ve günlük stok takibi sistemde yapılsın: ürün ve eşdeğer arama, raf bazlı stok, basit giriş/çıkış ve ayırma, raf sayımı, hareket geçmişi. Mal kabul belgesi, toplama listeleri, transfer/ikmal, müşteri siparişi ve satış raporları T2'de gelir.

Kaynaklar: onaylı plan `docs/plan/envanter-mvp-plani.md`, terimler `GLOSSARY.md`, kararlar `docs/adr/0001`–`0006`.

## İş maddeleri

| No | İş | Bağımlı olduğu |
|---|---|---|
| 01 | Kimlik ve oturum | – |
| 02 | Yetki: izin kataloğu, roller, kişisel izin, kanal | 01 |
| 03 | Kayıtlı cihaz ve giriş kısıtları | 01, 02 |
| 04 | Lokasyon ve cari | 02 |
| 05 | Katalog çekirdeği | 02 |
| 06 | Kayış profilleri | 05 |
| 07 | Eşdeğerlik motoru ve tabloları | 05, 06 |
| 08 | Arama ve Raf Sorgula | 07, 10 |
| 09 | Raflar ve etiketler | 04 |
| 10 | Stok çekirdeği | 05, 09 |
| 11 | Stok işlemleri ve basit ayırma | 04, 10 |
| 12 | Raf sayımı | 10 |
| 13 | Excel içe ve dışa aktarım | 04, 05, 07, 09 |
| 14 | Açılış stoğu aktarımı | 10, 13 |
| 15 | Hareket geçmişi ve stok durumu | 10 |
| 16 | Arayüz kabuğu ve ana sayfa | 02 |
| 17 | SignalR ile anlık güncelleme | 10 |
| 18 | Canlıya geçiş | 01–17 |

## Bitti sayılır

- Kullanıcının stok Excel'i deneme modunda hatasız içe alınır ve canlıda açılış yapılır.
- iPhone'dan raf QR'ı ve ürün barkodu okunur; `6004 2RS` araması eşdeğerlik katmanlarını doğru sırayla verir.
- Altı kullanıcı kendi rolleri, kanalları ve kayıtlı cihazlarıyla çalışır.
- Mimari, birim ve LocalDB entegrasyon testlerinin hepsi yeşildir.

> **2026-12-21 (sahip kararı):** canlıya geçiş T2 sonrasına ertelendi. Canlıda açılış, T2 bittikten sonraki canlıya geçişte (iş 18) yapılır; öbür ölçütler T1 için geçerliliğini korur.

## Kapsam dışı (T2 ve sonrası)

Mal kabul belgesi, uyuşmazlık ve raflama listesi; toplama listeleri ve depodan getir; transfer ve ikmal; Sipariş türü müşteri siparişi, Gidecekler ve dağıtım listesi; dönemsel tam sayım ve sayım görevleri; satış miktar raporları ve alım önerisi; Bekleyen İşler paneli.
