# 12 – Geç gelen bir cevap çıkışı geri alabilir

Status: needs-triage

10 numaralı iş düzeltilirken bulundu (2027-01-02); düzeltilmedi. Yalnız tarayıcıda. **Canlıya geçişten önce karar verilecek.**

- **Neden:** Oturumlu bir isteğin her cevabı oturum çerezini yeniler (`IdentityModule.cs`, `ValidationInterval = TimeSpan.Zero`). Çıkış (`AuthEndpoints.LogoutAsync`) yalnız çerezi siler; oturum sunucuda geçerli kalır. Tarayıcı bir cevabın çerezini ne zaman gelirse alır.
- **Nasıl ölçüldü:** Test sunucusunda geçici bir testle; sonra `/api/auth/me` soruldu.

| Geç gelen cevap | `/api/auth/me` sonra kimi söylüyor |
|---|---|
| 200, çıkıştan sonra, henüz kimse girmemiş | ilk kişiyi, şifresiz |
| 200, sıradaki kişi girdikten sonra | **ilk** kişiyi |
| sunucunun sonlandırdığı bir oturumun 401'i, sıradaki kişi girdikten sonra | kimseyi; sıradaki kişinin çerezi silinir |

- **Kullanıcı ne görür** (ölçümden çıkarıldı, ekranda görülmedi): ilk durumda giriş sayfası, yenileyince ilk kişinin ekranları. İkincisinde ekran ikinci kişiyi gösterir, sunucu ilk kişinin adını yazar ve onun izinlerini kullanır.
- **Ne zaman:** İlk durum için çıkışın cevabından sonra cevaplanan bir istek yeter (örneğin hâlâ yüklenen bir liste). Öbür ikisi yavaş ağ ister.
- **Olağan çıkışta canlı bağlantı:** Kapanış istekleri oturum çerezi olmadan 401 alır (ölçüldü). Sunucu oturumu kendisi sonlandırdıysa geç bir 401 yine yeni kişinin çerezini silebilir.

## Aynı türden, daha eski: olağan API çağrısının geç 401'i sıradaki kişiyi çıkarır

Yalnız okundu (`SessionExpiryHandler.cs`; canlı bağlantıya eklenen soru burada yok). Önceki kişiye ait bir çağrının geç 401'i sıradaki kişinin oturumunu bitirir. Olabileceği haller:

- sunucu ilk kişinin oturumunu sonlandırmış (şifre sıfırlama, pasife alma, süre) ve yolda iki ya da daha çok çağrı var;
- çıkıştan hemen sonra, bitmekte olan bir ekran ya da zamanlayıcı çerezsiz bir çağrı yollamış;
- 403 alan bir çağrı `/api/auth/me`'yi sonraki girişten önce sormuş, 401'i sonra gelmiş.

Olağan bir çıkış, önceden yollanmış çağrılarda bunu yapmaz. Cevabın, sıradaki kişinin ad ve şifre yazmasından uzun sürmesi gerekir; bu çağrılara program süre sınırı koymaz (.NET'in 100 saniyesi, Excel dosyalarında 15 dakika).

## Bilinmeyenler

- Gerçek tarayıcıda ve telefonda denenmedi.
- Masaüstü uygulaması token'ı başlıkta yollar; etkilenmemesi beklenir (yalnız okundu).

## Olası yollar (karar verilmedi)

- Çıkışta oturumu sunucuda da geçersiz kılmak.
- İstemcide, önceki oturuma ait isteklerin çıkışta iptal edilmesi ve 401'lerinin sayılmaması. Tek başına çerezin geri gelmesini önlemeyebilir.
