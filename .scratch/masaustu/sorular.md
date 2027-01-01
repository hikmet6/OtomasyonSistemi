# Masaüstü uygulaması: sahibin kararları

Status: needs-triage

CRM'den sonra yapılır (S55). Kararlar 2027-01-01'de verildi. Henüz şartname ve iş kaydı yok.

| Soru | Karar |
|---|---|
| İşletim sistemi | Yalnız Windows (şimdilik) |
| S48. İnternetsiz çalışsın mı? | Hayır. İnternet gerekir |
| S49. Asıl beklenti | a) uygulama içi sekmeler, b) pencere sormadan doğrudan yazdırma. Klavye kısayolları istenmedi |
| S50. Yazıcı | Epson L3250 (A4, mürekkep püskürtmeli). Etiket yazıcısı yok |
| S51. Barkod okuyucu | Şu an yok, ileride olabilir |
| S52. Bilgisayarlar | 4 adet: 2 Windows 10 (Windows 11'e geçirilemiyor), 2 Windows 11. Program ikisinde de çalışmalı |
| Görünüm | DIA yazılıma benzer bir düzen kullanılabilir (logosu, metni ve çizimleri kopyalanmaz) |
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
- Epson L3250'ye pencere sormadan yazdırma: kağıt boyu ve yazıcı seçimi, raf etiketi sayfası, toplama listesi, fişler ve teklif PDF'i.
- Kurulum dosyasının imzası: imzasız kurulumda Windows uyarı gösterir.
- `ILiveTransport` ve token ile giriş (ADR 0004, ADR 0014).
