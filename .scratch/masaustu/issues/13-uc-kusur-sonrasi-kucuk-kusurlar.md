# 13 – Üç kusur düzeltilirken görülen küçük eski kusurlar

Status: needs-triage

2027-01-02'de 10 ve 11 numaralı işler ve lokasyon seçimi düzeltilirken görüldü; düzeltilmedi. "ölçüldü": çalıştırılıp görüldü. "yalnız okundu": koddan çıkarıldı.

## Giriş ve sunucu komutu

- İçinde U+FFFE olan bir kullanıcı adı girişte 500 verir (`SignInFlow.cs`, `RunAsync`). ölçüldü
- Giriş izni olmayan bir cihazda doğru şifre günlükte satır bırakmaz (`SignInFlow.cs`, "Bu cihazdan giriş yetkiniz yok"). yalnız okundu
- Yazılan adda virgüle ya da paranteze benzeyen işaretler (U+201A, tam genişlikli biçimler) günlük satırının alanlarına hâlâ benzer; gerçek adres sonda kalır (`SignInFlow.cs`, `PlainTyped`). ölçüldü
- `status`, "Onaylı cihazlar" listesinde cihaz adını süzmeden yazar (`AdminCommand.cs`, `StatusAsync`). yalnız okundu

## Lokasyon ve Hızlı İşlem

- Başlangıç lokasyonu okunurken seçilen lokasyonu o okuma ezebilir (listeler, üst çubuk). yalnız okundu
- `LocationPreference.ReadAsync` yalnız `JSException` yakalar. yalnız okundu
- Hızlı İşlem: lokasyon değiştikten sonra eski rafın satırları okunamazsa hata yazısı boş kutunun altında çıkabilir (`QuickOperationPage.razor`, `LoadRowsAsync`). yalnız okundu
- Hızlı İşlem: kayıt sürerken sonuçlanan bir raf araması (kayıttan önce başlamış) ayrıca ele alınmadı (`QuickOperationPage.razor`, `LoadBinAsync`). yalnız okundu

## Canlı bağlantı (`SignalRLiveTransport.cs`)

- Takılan bir deneme arka plandan dönüşle kesilmez. Süreler SignalR istemcisinde ölçüldü: negotiate ve ilk long poll 120 sn, el sıkışma 15 sn ve üstü; WebSocket bağlantısında sınır yok (130 sn sonra hâlâ deniyordu). ölçüldü
- Dönüş, tam başlamakta olan bir denemeyi iptal edebilir; sıradaki 2 sn sonra gelir. yalnız okundu
- Hata fırlatan bir `StateChanged` dinleyicisi denemeleri bitirebilir. yalnız okundu

## Yalnız günlük

- Tarayıcının vazgeçtiği bir istek hata olarak yazılır (`OrderReader.CloseEmptyAsync`). ölçüldü
- Bağlantı o sırada kopunca `LiveHub.OnConnectedAsync` de hata yazar. ölçüldü

## Test boşlukları

- Reddedilen bir yönetici komutunun geri alındığını tutan test yok.
- `SignalRLiveTransport`: `stoodSince`'in boş olma kuralını tutan test yok.
- `SignalRLiveTransport`: `NextTryAsync`'te olayların kilit dışında bildirildiğini tutan test yok.
