# Kurulum öncesi liste ve bilgi formu

> **Bu forma parola ve özel anahtar yazmayın.** Onlar parola yöneticisinde ve ayrı bir kağıtta durur.

## Satın alınacaklar
- [ ] **Alan adı**, `firma.com.tr` (hosting.com.tr). Kayıt sahibi firma unvanı ve vergi numarasıyla. Şimdi alınabilir.
- [ ] **VPS Medium**, işletim sistemi **Ubuntu 24.04**, veri merkezi **İstanbul**. Canlıya geçmeden yaklaşık iki hafta önce.
- [ ] Windows lisansı, kontrol paneli ve ek uygulama **seçilmedi**. KDV sepette kontrol edildi.
- [ ] **Yedek yeri**, sunucunun dışında: FTP/SFTP yedek alanı ya da rclone'un desteklediği bir bulut depolama.
- [ ] **İzleme servisi** (isteğe bağlı): gece yedeği gelmezse e-posta atan bir servis.
- [ ] **Parola yöneticisi** (yoksa bir tane kurun).

## Bilgisayarda hazır olacaklar
- [ ] Git for Windows (Git Bash onunla gelir)
- [ ] .NET 10 SDK
- [ ] Proje klasörü güncel ve GitHub'a gönderilmiş
- [ ] SSMS (yalnız veritabanına bakmak isterseniz)

## Site ve firma bilgileri
| Bilgi | Yazın |
|---|---|
| Alan adı | |
| Sitenin adresi (`stok.` ile başlar) | |
| Firma adı (teslim fişinde basılır, sonradan Firma Bilgileri ekranında değişir) | |
| İlk yöneticinin kullanıcı adı (Türkçe harf ve boşluk yok) | |
| İlk yöneticinin adı soyadı | |
| İkinci yöneticinin adı soyadı | |
| Sunucunun IP adresi (satın alınca) | |
| Sunucunun panel adresi | |

## Sabit IP adresleri
O yerin internetine bağlı bir bilgisayarda Google'a "ip adresim" yazın.

| Yer | Sabit IP adresi | İnternet sağlayıcı |
|---|---|---|
| Depo | | |
| Mağaza 1 | | |
| Mağaza 2 | | |
| Mağaza 3 | | |

Bu adresler iki işe yarar: sunucunun yönetimi yalnız bu yerlere açılır ve istediğiniz personel yalnız bu yerlerden girer.

## DNS
- [ ] Alan adının DNS ekranında **A kaydı**: ad `stok`, değer sunucunun IP adresi

## Yedek yeri
| Bilgi | Yazın (parola hariç) |
|---|---|
| Türü (FTP / SFTP / bulut) | |
| Adresi | |
| Kullanıcı adı | |
| Klasör adı | |

## Önceden verilecek kararlar
| Karar | Yazın |
|---|---|
| Satış personeli depoyu görebilir mi | **Evet** (depoda Görüntüle). Adları: |
| Hareket geri alma yetkisi kimde olacak | |
| Yalnız işyerinden girecek kişiler | |
| Telefon simgesi için logo dosyası hazır mı (yoksa geçici simge kalır; fişlerdeki logo Firma Bilgileri ekranından yüklenir) | |
