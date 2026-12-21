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
