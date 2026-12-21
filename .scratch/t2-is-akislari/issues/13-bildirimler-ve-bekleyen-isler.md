# 13 – Bildirimler ve Bekleyen İşler

Status: needs-triage
Blocked by: 02, 03, 04, 05, 06, 09, T1-16, T1-17

## Kapsam

- Sunucuda bildirim saklama ve okundu; zilde bildirim listesi (sayaçlar kalır).
- Bildirim üreten olaylar: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım, bekleyen sipariş ürününün gelmesi (03).
- Bekleyen İşler kaynaklarının tamamlanması ve denetimi: raflanacak, toplanacak, gelecek transfer, rafa geri alınacak, süresi dolan ayırma, sayım görevi, tanımsız ek, onay bekleyen cihaz ve belge.

## Kabul ölçütleri

- Bildirim yalnız izni ve lokasyonu olan kullanıcıya gider.
- Okundu bilgisi kişiye bağlıdır: bir cihazda okunan öteki cihazda da okunmuş görünür.
- Her iş rozette bir kez sayılır; ikinci cihazda sayfa yenilenmeden güncellenir.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S26 (sahip): "okundu" kişiye bağlı.
- S27: yalnız eylem isteyen olaylar: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım.
- S8 (sahip): "bekleyen ürün geldi" uyarısı da eylem isteyen olaydır (03).
- Çelişki 10: T2'de yalnız kalan kaynaklar ve bildirim saklama.
