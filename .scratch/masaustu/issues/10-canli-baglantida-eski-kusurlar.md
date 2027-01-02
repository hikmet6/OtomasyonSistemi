# 10 – Canlı bağlantıda eskiden kalan kusurlar

Status: resolved

01 numaralı iş incelenirken bulundu. Taşımadan önce web'de de vardı, şimdi de aynı davranıyor; bu yüzden 01'de dokunulmadı.

## 1. Arka plandan dönüşte bağlantı 30 saniyeye kadar gelmeyebilir

- **Kullanıcı ne görür:** Telefon uyandıktan sonra listeler 30 saniyeye kadar eski kalır ve bağlantı kesik işareti durur.
- **Ne zaman:** Uygulama öne geldiğinde bir bağlantı denemesi sürüyorsa dönüş hiçbir yere not edilmez. O deneme başarısız olursa sıradaki bekleme süresinin tamamı beklenir.
- **Nasıl ölçüldü:** Gerçek WebAssembly'de (penceresiz Edge), hem WebSockets hem long polling ile aynı sonuç: 5. deneme sürerken dönülünce bağlantı ancak 30 sn sonra, 1. deneme sürerken dönülünce yaklaşık 2,2 sn sonra geldi.
- **Yeri:** `src/Web/Otomasyon.Web.Http/SignalRLiveTransport.cs`, `BackInForegroundAsync` ve denemeler arasındaki bekleme (`StartUntilUpAsync`, `WaitAsync`).

## 2. Çıkıştan sonra giren kişi giriş sayfasına geri atılabilir

- **Kullanıcı ne görür:** Aynı sayfada çıkıştan sonra giriş yapan sıradaki kişi giriş sayfasına geri döner.
- **Ne zaman:** Yalnız long polling'de. Çıkıştan sonra eski bağlantı kapatılırken oturumsuz iki istek gider: SignalR'ın kapanış iletisi (`POST /api/live`) ve `DELETE /api/live`; ikisi de 401 alır. `SessionExpiryHandler` 401'in kimin oturumuna ait olduğuna bakmadan oturumu bitirir. Cevap sıradaki kişi girdikten sonra gelirse onun oturumu biter.
- **Nasıl ölçüldü:** Yayımlanmış istemci, `DELETE`'e 2,5 sn ve 6 sn sonra cevap veren taklit bir sunucuya karşı denendi; olay yeniden üretildi. WebSockets'te ve cevap hemen geldiğinde olmadı. Gerçek API host'una karşı (test sunucusunda) ölçüldü: iki istek de 401 aldı; WebSockets'te çıkıştan sonra istek gitmedi.
- **Yeri:** `src/Web/Otomasyon.Web.Http/SessionExpiryHandler.cs` ile `src/Web/Otomasyon.Web.Client/BrowserLiveTransport.cs`.

## 3. Hub bağlantıyı alıp hemen bırakırsa istemci beklemeden yeniden bağlanır

- **Kullanıcı ne görür:** Ekranda ne göründüğüne bakılmadı. Ölçülen, istemcinin art arda bağlanmasıdır: aynı bilgisayarda saniyede yaklaşık 750-870 kez.
- **Ne zaman:** Hub bağlantıyı kabul edip hemen keserse (`LiveHub` kimlik ya da geçerli oturum bulamazsa). Bunun için olağan dışı bir an gerekir: oturum, denetim ile bağlantı arasında biter.
- **Nasıl ölçüldü:** Aynı bilgisayarda, eski ve yeni kodla; ikisinde de aynı sıklık.
- **Yeri:** `src/Web/Otomasyon.Web.Http/SignalRLiveTransport.cs`, `Closed` işleyicisi (`Build`) ve beklemesiz ilk deneme (`StartUntilUpAsync`).

## Bilinmeyenler

- Üç kusurun canlıda görülüp görülmediği.
- 2: Gerçek sunucunun bu iki isteğe verdiği cevabın, sıradaki kişi girdikten sonraya kalacak kadar gecikip gecikmediği.
- 3: Gerçek sunucuda bu ana düşülüp düşülmediği ve düşülürse döngünün ne kadar sürdüğü.

Ne zaman yapılacağına karar verilmedi.

## Comments

**2027-01-02 — üç kusur da düzeltildi.** Yukarıdaki "Yeri" satırlarındaki `WaitAsync` artık `NextTryAsync`'tir.

1. Arka plandan dönüş, bir deneme sürerken de denemeleri baştan başlatır (o deneme başarısız olursa hemen, sonra 2, 5, 10, 30 sn).
2. Durdurulan bağlantının geç gelen 401 ya da 403 cevabı artık kimsenin oturumunu kapatmaz.
3. 5 saniye dolmadan düşen bağlantı başarısız deneme sayılır; beklemeler uzar.

- **Commit'ler:** ff79b651, 38d5d7c2, 26d8247e, 37a89976, d2f44981, 47eb3a51.
- **Açık kalanlar:** takılan bir deneme dönüşle kesilmez; dönüş yeni başlayan bir denemeyi bozabilir; `StateChanged` dinleyicisi hata fırlatırsa denemeler biter (13 numaralı kayıt). Tarayıcıda geç gelen cevabın çıkışı geri alması ayrı kayıttır (12). Penceresiz tarayıcıda denendi: dönüşten sonra 1-2 saniyede bağlandı (önce 30-31), geç 401 sıradaki kişiyi çıkarmadı, hemen kesen hub 0, 2, 7, 17 ve 47. saniyelerde denendi (önce 10 saniyede 199 kez). Gerçek telefonda ve https ile denenmedi.
