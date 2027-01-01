# Acil durum kartı

Yazdırıp güvenli bir yerde saklayın. Ayrıntılar yönetim kılavuzundadır.

| | Yazın (parola yazmayın) |
|---|---|
| Sunucu IP adresi | |
| Site adresi | |
| Sağlayıcı paneli ve destek telefonu | |
| Yedeğin özel anahtarının yeri | |

Sunucuya giriş: bir mağazadan ya da depodan, Git Bash'te
```bash
ssh root@SUNUCU_IP
```

## Site açılmıyor
Birkaç dakika bekleyin, sonra sunucuda:
```bash
sudo systemctl status otomasyon mssql-server caddy
```
Üçü de `active (running)` olmalı. Hatanın nedeni (bölüm 9):
```bash
sudo journalctl -u otomasyon -n 100
```

## Kimse giriş yapamıyor (bölüm 10)
```bash
sudo otomasyon-admin status
```
| Durum | Komut |
|---|---|
| Cihaz onay bekliyor | `sudo otomasyon-admin approve-device CIHAZ_NO --kind desktop` (telefonda `phone`, masaüstü uygulamasında `app`) |
| Yalnız işyeri ağına kısıtlı | `sudo otomasyon-admin clear-work-network KULLANICI` |
| Kilitli ya da pasif | `sudo otomasyon-admin activate KULLANICI` |
| Şifre unutuldu | `sudo otomasyon-admin reset-password KULLANICI` |

## Yayın başarısız oldu (bölüm 11)
Ekrandaki son satırlar ne yapılacağını söyler. `ESKİ SÜRÜM ÇALIŞIYOR` yazıyorsa iş sürer.

## Veriler bozuldu, yedekten dönülecek (bölüm 12)
**Yedekten sonra girilen her şey silinir.** Önce geliştiriciye danışın. Özel anahtar gerekir.
```bash
sudo otomasyon-restore --real latest
```

## Sunucuya SSH ile girilemiyor (bölüm 13)
1. Öteki mağazadan ya da depodan deneyin.
2. Olmuyorsa sağlayıcının panelindeki **konsoldan** kullanıcı adı ve parolayla girin.
3. Kılavuzun 13. bölümünü izleyin.

## Telefon ya da bilgisayar çalındı
**Cihazlar** ekranında o cihazı **İptal et**. Kullanıcının şifresini **Kullanıcılar** ekranından sıfırlayın.
