# Masaüstü uygulaması: sahibin kararları

Status: needs-info

CRM'den sonra yapılır (S55). Kararlar 2027-01-01'de verildi. Şartname `spec.md`, iş kayıtları `issues/` altındadır. S90, S91 ve S92 cevaplandı; yalnız iki Windows 10 bilgisayarın `winver` sonucu bekleniyor (S91).

| Soru | Karar |
|---|---|
| İşletim sistemi | Yalnız Windows (şimdilik) |
| S48. İnternetsiz çalışsın mı? | Hayır. İnternet gerekir |
| S49. Asıl beklenti | a) uygulama içi sekmeler, b) pencere sormadan doğrudan yazdırma. Klavye kısayolları istenmedi. (b) 2027-01-01'de sonraya bırakıldı: "Yazdırda ekstra pencere açılmama görevini daha sonraya bırakabiliriz." |
| S50. Yazıcı | Epson L3250 (A4, mürekkep püskürtmeli). Etiket yazıcısı yok |
| S51. Barkod okuyucu | Şu an yok, ileride olabilir |
| S52. Bilgisayarlar | 4 adet: 2 Windows 10 (Windows 11'e geçirilemiyor), 2 Windows 11. Program ikisinde de çalışmalı |
| Görünüm | DIA yazılıma benzer bir düzen kullanılabilir (logosu, metni ve çizimleri kopyalanmaz). Sahip 2027-01-01'de bir ekran görüntüsü verdi: "Masaüstü uygulamasının front-end tasarımı için bunu referans alabillirsin." Görüntü başka bir firmanın programıdır, depoya konmaz; ondan alınan düzen `spec.md` "Görünüm" bölümündedir |
| S53. Hızlı kullanıcı değiştirme | Evet |
| S54. Web bilgisayarlarda açık kalsın mı? | Evet, yedek olarak |
| S55. Zamanı | CRM'den sonra |

## Sorulmadan kurulacaklar (sonradan değişebilir)
- Program açılışta kendini günceller.
- Her bilgisayar bir kez yönetici onayından geçer ("Masaüstü uygulaması" kanalı, ADR 0004).
- Stok verisi bilgisayarda saklanmaz.
- Okuyucu gelirse klavye gibi yazan USB okuyucu çalışacak biçimde yer bırakılır; özel çalışma yapılmaz.

## Başlarken bakılacaklar
- İki Windows 10 bilgisayar 22H2 sürümünde olmalı. WebView2 orada en az Ekim 2028'e kadar güncellenir (Microsoft Edge yaşam döngüsü sayfası); .NET 10'un desteği resmi listeden doğrulanmalı.
  - Bulunan: WebView2 tarihi doğrulandı; .NET 10 listesinde Windows 10 22H2 yok; bilgisayarların sürümüne henüz bakılmadı. [Araştırma §1, §3](arastirma-calisma-ortami.md)
- Epson L3250'ye pencere sormadan yazdırma: kağıt boyu ve yazıcı seçimi, raf etiketi sayfası, toplama listesi, fişler ve teklif PDF'i.
  - Bulunan: belgeye göre sayfalar pencere sormadan basılabilir; A4 ayarda açıkça verilmeli, yazıcı her kenarda en az 3 mm boşluk bırakır; yöntem denendi ve karara bağlandı (ADR 0037); Epson'da henüz denenmedi. [Araştırma §1-4](arastirma-yazdirma-ve-kurulum.md)
- Kurulum dosyasının imzası: imzasız kurulumda Windows uyarı gösterir.
  - Bulunan: doğru; Windows 11'de Smart App Control açıksa program engellenebilir (S90). [Araştırma §6](arastirma-yazdirma-ve-kurulum.md)
- `ILiveTransport` ve token ile giriş (ADR 0004, ADR 0014).
  - Bulunan: token .NET tarafında tutulur ve SignalR istemcisi onu başlıkta yollar; karar ADR 0034. [Araştırma §7](arastirma-calisma-ortami.md)

## Sahibe sorulacaklar

### S90. Program için ücretli bir imza alalım mı?

İmzasız programda Windows, ilk kurulumda her bilgisayarda bir kez "Windows PC'nizi korudu" uyarısı gösterir. Güncellemelerde uyarı beklenmez. Microsoft'un kendi ucuz imza hizmeti Türkiye'ye açık değil. Başka bir kurumdan imza yılda yaklaşık 129 USD ve ayrıca 379 USD'lik bir cihaz ister; uyarı da hemen kalkmaz.

Önerim: almayalım.

**Cevap (2027-01-01): hayır, alınmaz.** Kurulum dosyası imzasız kalır; rehberin kurulum bölümü Windows uyarısını ve Smart App Control denetimini anlatır.

### S91. İki Windows 10 bilgisayarla ne yapalım?

Programın bu bilgisayarlarda çalışması beklenir, ama Windows 10'un bu sürümü (22H2) için Microsoft söz vermiyor. Windows 10 ayrıca Ekim 2025'ten beri ücretli işletme desteği alınmadan güvenlik güncellemesi almıyor. Bu destek Pro sürümünde var. Liste fiyatı ilk yıl 61 USD'dir, her yıl iki katına çıkar ve geçmiş yıl da ödenir: Ekim 2027'ye kadar bilgisayar başı 183 USD. Türkiye'de satıcı fiyatı farklı olabilir.

Önerim: şimdilik oldukları gibi başlayalım, sorun çıkarsa tarayıcıdan çalışalım ve bu iki bilgisayarı yenilemeyi planlayalım. İkisinde de `winver` yazıp sürümün 22H2 olup olmadığına ve Home mu Pro mu olduğuna bakın.

**Cevap (2027-01-01): evet.** İki bilgisayar masaüstü uygulamasıyla başlar; çalışmazsa tarayıcı kullanılır. `winver` sonucu henüz gelmedi: sürüm ve Home/Pro bilinmiyor.

### S92. Deneme için bu bilgisayara geçici bir sanal yazıcı ekleyebilir miyiz?

Pencere sormadan yazdırmayı denemek için, kâğıda basmak yerine bir şey sormadan PDF dosyası yazan bir yazıcı gerekir. Eklemek bir Windows ayarını değiştirir; deneme bitince kaldırılır.

Önerim: evet.

**Cevap (2027-01-01): evet.** "Otomasyon Deneme Yazicisi" eklendi. İş bitince yazıcı, bağlantı noktası ve `C:\Users\Public\Documents\OtomasyonDeneme` klasörü kaldırılır. Sahibin varsayılan yazıcısı "Microsoft Print to PDF"dir ve öyle kalmalıdır. "Windows'un varsayılan yazıcımı yönetmesine izin ver" ayarı açık olduğu için her deneme baskısı deneme yazıcısını varsayılan yapar; ayara dokunulmaz, varsayılan her denemeden hemen sonra geri alınır. Deneme yazıcısı yalnız bu iş bitene kadar durur; sonraya bırakılan pencere sormadan yazdırma işi (S49) için yeniden evet gerekir.

## Canlıya geçişte bakılacak

İki Windows 11 bilgisayarda Smart App Control'ün açık olup olmadığına bakılır, çünkü açıksa Windows imzasız programı engelleyebilir ve yalnız bu programa izin vermenin yolu yoktur.
