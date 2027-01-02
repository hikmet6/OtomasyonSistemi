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
- Hızlı İşlem: kayıt sürerken sonuçlanan bir raf araması (kayıttan önce başlamış) ayrıca ele alınmadı (`QuickOperationPage.razor`, `LoadBinAsync`). yalnız okundu
- Yeni sipariş: eski lokasyon için gelen ret, sonraki kayda kadar ekranda kalır. yalnız okundu
- Stok Giriş ve Stok Çıkış: cevabı gelmeyen bir kayıttan sonra başka lokasyon seçilir ve onun rafları gelirse satırdaki raf düşer; ilk lokasyona dönünce "kaydedilmiş olabilir" uyarısı geri gelmez. yalnız okundu
- Stok Çıkış: yeni lokasyonun rafları gelene kadar eski lokasyonun raf önerisi ekranda kalır. O anda kaydedilirse stok doğru lokasyonun rafından düşer, ama onay yazısı rafı adıyla söylemez ("Belirtilmemiş"). ölçüldü
- Cevabı gelmeyen bir kayıttan sonra sayfa "Sunucuya ulaşılamadı… tekrar deneyin" der; kaydedilmiş olabileceğini yalnız sayfadan çıkarken sorar. ölçüldü
- Raf Taşı, Muhafaza Değiştir: cevabı gelmeyen form bir lokasyonda beklerken öbüründe ürün seçilir ve kartı okunurken geri dönülürse kart, geri gelen forma yazılır; seçilen birim ana birime döner, kayıt yeni anahtarla gider (`ProductPicker.razor`). Lokasyon düzeltmesiyle geldi. ölçüldü
- Raf Taşı: cevabı gelmeyen "Taşı" formunda "Düzelt" sekmesine geçip lokasyon değiştirilir ve dönülürse form "Düzelt" altında, uyarısız gelir. Lokasyon düzeltmesiyle geldi. ölçüldü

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
- Geri gelen formun notunu, nedenini ve seçili satırını tutan test yok (Raf Taşı, Muhafaza Değiştir, "Hasarlıya al").
- `OperationLocationSelect`: `OnChosen` olayının rafları bekletmediğini tutan test yok. `QuickOperationPage.razor` içindeki `mayMove` reddi ve `QuoteOrderDialog` içindeki `OnReadAgain` için de yok.
