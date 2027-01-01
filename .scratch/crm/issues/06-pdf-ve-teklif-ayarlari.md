# 06 – PDF ve teklif ayarları

Status: ready-for-agent
Blocked by: 05, 13

## Kapsam

- MigraDoc 6.2.4 ile sunucuda PDF (ADR 0031), gömülü Noto Sans Regular/Bold.
- A4 dikey: logo ve firma bilgisi, teklif no ve revizyon, tarih, geçerlilik, müşteri ve adresi, ilgili kişi, konu, satır tablosu, toplamlar, koşullar, hazırlayan, onay kutusu, sayfa x / y.
- Gönderirken PDF aynı transaction'da saklanır; `GET /api/quotes/{id}/revisions/{no}/pdf`; "PDF aç" ve "PDF indir".
- Teklif Ayarları (`/teklif-ayarlari`, `Crm.QuoteSettings.Manage`): banka bilgisi, varsayılanlar, genel koşullar, örnekle önizleme; firma bilgileri ve logo 13'ün ekranındandır.

## Kabul ölçütleri

- [x] Mimari testi paket sürümünün tam 6.2.4 olduğunu ve yalnız Crm projesinin kullandığını denetler.
- [ ] "ğşıİçöü ₺ €" kalın yazı dahil Linux'ta üretilen PDF'te doğru çıkar.
- [x] Çok sayfalı teklifte tablo başlığı yinelenir, satır bölünmez, uzun metin sütununda sarar.
- [x] Alternatif kalem satırının altında "Alternatif" diye basılır ve "Alternatif kalemler toplama dahil değildir." yazar.
- [x] İskonto gösterimi kapalıyken liste fiyatı, iskonto sütunu ve satırı PDF'te ve üst verisinde yoktur.
- [x] İç not, stok, maliyet, bilgi kuru ve müşterinin öbür kişisel bilgileri basılmaz.
- [x] Gönderilmiş revizyon her zaman saklanan baytları verir; taslağın her sayfasında "TASLAK" vardır; dosya adı `TK-000001-R2.pdf`.
- [x] PNG/JPEG olmayan, 1 MB'ı ya da kenarda 3000 pikseli aşan logo reddedilir.
- [x] Firma adı boş kaydedilemez (issue 13); bu yüzden gönderirken "firma adı boş" durumu oluşmaz.
- [x] Açma ve indirme `Otomasyon.Web.Ui` içindeki tek arayüzden geçer.

## Notlar

- Linux ölçütü açık: canlıya geçişte Ubuntu sunucusunda denenir (`.scratch/t1-excelin-yerine/issues/18-canliya-gecis.md`). Ubuntu 24.04'te `dotnet test --project tests/Otomasyon.Modules.Crm.Tests` bir kez çalıştırılır (veritabanı istemez, işletim sistemi koşulu yoktur) ve bir PDF'e gözle bakılır.
- "PDF aç" sekmesinden kaydedilirse tarayıcı rastgele ad önerebilir (`blob:` adresi); doğru adla kaydeden düğme yanındaki "PDF indir"dir. Kabul edildi.
