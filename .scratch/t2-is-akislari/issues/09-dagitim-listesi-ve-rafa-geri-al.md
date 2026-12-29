# 09 – Dağıtım listesi ve rafa geri al

Status: needs-triage
Blocked by: 04, 08

## Kapsam

- Gidecekler'den dağıtım listesi (müşteri/adres/kalem) yazdırılır; araç ve şoför kaydı yok.
- Araç dönünce teslim edilenler "teslim edildi" işaretlenir; satış o anda yazılır (teslim fişi: 04).
- Sipariş iptali ya da değişikliğinde çıkan ürünler Rafa Geri Al listesine düşer; sistem önceki rafı ve eski muhafaza durumunu önerir (değiştirilebilir).
- Rafa Geri Al ekranı (telefon).

## Kabul ölçütleri

- Liste yazdırmak ya da araç çıkışı satış yazmaz; "teslim edildi" işaretlenene kadar mal Gidecekler'de durur.
- Teslim edilemeyen mal Gidecekler'de kalır ya da rafa döner; kayıtsız durum yoktur.
- Rafa dönüş parti ve muhafaza bilgisini korur.
- Bekleyen İşler'de "rafa geri alınacak" görünür.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S20 (sahip): satış, araç dönüp "teslim edildi" işaretlenince yazılır.
- S21: rafa geri alınırken eski muhafaza durumu hazır gelir, değiştirilebilir.

## Comments

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- Dağıtımdaki satış yine teslimdir (`Deliver` + teslim fişi) ve araç dönünce yazılır (S20).
- "Rafa geri alınacaklar", Gidecekler'den `Unreserve` üstüne kurulur.

**2026-12-28 — 05'ten devir (ADR 0019).** Yeni bir öneri yeri açılırsa sıra `PickOrder.Sort`'tan geçmelidir.

**2026-12-28 — 06'dan devir (ADR 0020).** Transferde Gidecekler'den rafa dönüş transfer ayrıntısındadır (`Unreserve`, yalnız Hazırlanıyor). Orada önceki raf ya da muhafaza önerisi yoktur, rafı kullanıcı seçer; öneri (S21) bu işte yapılır.

**2026-12-29 — 08'den devir (ADR 0021).** İptal edilmiş siparişin depoda toplanmış malı (bağlı transferin Gidecekler'i) da "rafa geri alınacak"tır; bugün transfer sayfasındaki uyarı ve "Rafa geri al" vardır, "Araç çıktı" reddedilir. Rafa geri alınacaklar listesi ve raf önerisi bu iştedir.
