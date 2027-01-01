# Sunucu kurulum ve yönetim kılavuzu

> **KAYBEDİLMEMESİ GEREKEN DÖRT ŞEY**
>
> | Ne | Ne işe yarar | Nerede saklanır |
> |---|---|---|
> | Yedeğin **özel anahtarı** (`AGE-SECRET-KEY-1...`) | Yedekleri açar. Kaybolursa **hiçbir yedek açılamaz**. | Parola yöneticisi **ve** dükkan dışında bir kağıt. Sunucuda durmaz. |
> | **SSH anahtarı** (bilgisayardaki `id_ed25519` dosyası) ve parolası | Sunucuya girmenizi ve yayın yapmanızı sağlar. | Bilgisayarda. Bir kopyası şifreli bir USB bellekte. |
> | **Sağlayıcı konsolu**: panel girişi, sunucunun kullanıcı adı ve parolası | SSH kapanırsa sunucuya girmenin tek yolu. | Parola yöneticisi. |
> | **Masaüstü imza anahtarı** (bilgisayardaki `masaustu-imza.pem` dosyası, 8. bölüm) | Bilgisayarlardaki masaüstü programı yalnız bu anahtarın imzaladığı sürümü alır. Kaybolursa program her bilgisayara elle yeniden kurulur. Başkasının eline geçmemeli: sunucuya da girerse bilgisayarlara program koyabilir. | Yayın yaptığınız bilgisayarda. Bir kopyası USB bellekte, kilitli bir yerde. Git'e ve sunucuya konmaz. |
>
> Yedek hedefinin (Google hesabı, client ID ve client secret) bilgilerini de parola yöneticisine yazın. Bunlar hiçbir yedeğin içinde yoktur.

Bu kılavuzda `stok.firma.com.tr` yerine kendi adresinizi, `SUNUCU_IP` yerine sunucunun IP adresini (sayılı adresini) yazın.
Komutlarda iki yer vardır: **Git Bash** (bilgisayarınızdaki komut penceresi) ve **sunucu** (SSH ile bağlandıktan sonraki pencere).
Git Bash'te yapıştırma: sağ tık › Paste. Parola yazarken ekranda hiçbir şey görünmez; bu normaldir.
## 1. Başlamadan önce
- [ ] Alan adı `firma.com.tr` (hosting.com.tr).
- [ ] VPS Medium (kiralık sunucu), **Ubuntu 24.04**, İstanbul. Windows lisansı, kontrol paneli ve ek uygulama seçmeyin.
- [ ] DNS'te (alan adının adres defteri) bir **A kaydı**: ad `stok`, değer `SUNUCU_IP`.
- [ ] Sunucu dışı yedek yeri: **Google Drive**. Tercihen yalnız yedek için açılmış bir Google hesabı (5. bölüm).
- [ ] Firma adı. Teslim fişinde ve teklifte basılır. Sonradan **Firma Bilgileri** ekranında değişir; logo, adres ve vergi bilgileri de oradan yazılır.
- [ ] İşyerlerinin ve deponun **sabit IP adresleri**. Her yerde, oranın internetine bağlı bir bilgisayarda Google'a "ip adresim" yazıp not edin; sabit olduğunu internet sağlayıcınızın kaydıyla karşılaştırın.
- [ ] Bilgisayarda Git for Windows (Git Bash onunla gelir) ve .NET 10 SDK (uygulamayı derleyen araç).
- [ ] Proje klasörü bilgisayarda, güncel ve GitHub'a gönderilmiş.
## 2. SSH anahtarı ve ilk giriş
SSH: sunucuya uzaktan, şifreli bağlanma. Anahtar: parola yerine geçen dosya.
Git Bash'i açın ve anahtarı üretin. Zaten anahtarınız varsa bu adımı atlayın.
```bash
ssh-keygen -t ed25519
```
Görmeniz gereken: dosya yeri sorulur (Enter), sonra iki kez anahtar parolası. Bir parola yazın ve saklayın.

Anahtarı sunucuya tanıtın. Sağlayıcının verdiği `root` (sunucunun yönetici kullanıcısı) parolası sorulur.
```bash
ssh-copy-id root@SUNUCU_IP
```
Görmeniz gereken: ilk seferde `yes/no` sorusu (`yes` yazın), sonunda bir anahtarın eklendiği bildirilir.
```bash
ssh root@SUNUCU_IP
```
Görmeniz gereken: sunucu parolası **sorulmadan** `root@...:~#` satırı. (Anahtar parolası sorulabilir.)

**Konsolu şimdi deneyin.** Sağlayıcının panelinde sunucunun konsolunu (VNC: ekrana uzaktan bakma) açın.
`root` ve parolasıyla girin. `root` parolanız yoksa SSH penceresinde belirleyin:
```bash
passwd
```
Görmeniz gereken: yeni parola iki kez sorulur, sonra başarı satırı. Konsoldan bu parolayla girin.
## 3. Kurulum
**Dosyaları kopyalayın.** Önce Git Bash'te proje klasörüne geçin (adında boşluk olduğu için tırnaklar gerekir):
```bash
cd "/d/AI Projects/Otomasyon"
```
Görmeniz gereken: satırda `/d/AI Projects/Otomasyon` yazar.
```bash
scp -r deploy root@SUNUCU_IP:
```
Görmeniz gereken: dosya adları ve `100%` satırları.

**Sunucuya girin ve tmux açın.** tmux: bağlantı kopsa da işi sürdüren pencere.
```bash
ssh root@SUNUCU_IP
```
Görmeniz gereken: `root@...:~#`.
```bash
tmux
```
Görmeniz gereken: altta yeşil bir çubuk. Bağlantı koparsa yeniden girin ve yazın:
```bash
tmux attach
```
Görmeniz gereken: kurulum ekranı kaldığı yerden.
```bash
sudo bash /root/deploy/server-setup.sh
```
Görmeniz gereken: `== Bilgiler ==` gibi başlıklar ve sorular. İlk kurulum uzun sürer.
### Sorular ve cevapları
| Soru | Cevap |
|---|---|
| `Sitenin adresi` | `stok.firma.com.tr` (küçük harf, `https://` yazmadan) |
| `Firma adı` | Gerçek firma adı. Tırnak, `\`, `$` kullanmayın. |
| `İlk yöneticinin kullanıcı adı` | 3-50 harf/rakam, Türkçe harf ve boşluk yok |
| `İlk yöneticinin adı soyadı` | Adınız |
| `İşyerlerinin ve deponun sabit IP adresleri` | **İlk çalıştırmada boş bırakın** (Enter). Adresleri ikinci çalıştırmada yazarsınız. |
| `Hazır bir açık anahtarınız varsa yazın (age1...)` | İlk kurulumda Enter. Yeni anahtar üretilir. |
| `YEDEĞİN ÖZEL ANAHTARI` gösterilir | `AGE-SECRET-KEY-1...` satırını parola yöneticisine **ve** kağıda yazın. Sonra son 6 karakterini yazın. Bir daha gösterilmez. |
| SQL Server lisansı | Koşulları okuyun. Kabul ediyorsanız `KABUL EDİYORUM` yazın. |
| `... konsoldan ... girmeyi denediyseniz DENEDİM yazın` | 2. bölümde denediyseniz `DENEDİM`. Denemediyseniz Enter. |

`Geçersiz değer` yazarsa aynı soru yinelenir.
Sonunda `KURULUM TAMAM. Yapılacaklar:` görünür. Listeyi okuyun. "Henüz yayın yok" ve yedek uyarıları şimdilik normaldir.

**Bu pencereyi kapatmayın.** İkinci bir Git Bash penceresi açıp girmeyi deneyin:
```bash
ssh root@SUNUCU_IP
```
Görmeniz gereken: yine sunucu parolası sorulmadan giriş. Giremezseniz **açık kalan pencerede**:
```bash
sudo rm /etc/ssh/sshd_config.d/10-otomasyon.conf ; sudo systemctl restart ssh
```
Görmeniz gereken: hata yazmaz; parolayla giriş yeniden açılır.

Yedek anahtarının **açık** yarısını da not edin (yeni sunucu kurarken sorulur):
```bash
sudo grep BACKUP_AGE_RECIPIENT /etc/otomasyon/backup.env
```
Görmeniz gereken: `BACKUP_AGE_RECIPIENT="age1..."`.
### SSH kapısını kontrol edin
Port: sunucudaki numaralı kapı; SSH çoğunlukla 22'dir.
```bash
sudo sshd -T | grep ^port
```
Görmeniz gereken: `port 22`.
```bash
systemctl show -p Listen ssh.socket
```
Görmeniz gereken: aynı numara.
```bash
sudo ss -Hltnp
```
Görmeniz gereken: `ssh` geçen satırda aynı numara; `1433` yalnız `127.0.0.1` ile başlar (veritabanı dışarıya kapalı).
### İkinci çalıştırma
Eksikleri tamamlar; ayarları, anahtarları ve veritabanını ezmez. Lisans sorulmaz.
Bunu **sabit IP'li yerlerden birinden** (mağaza ya da depo) yapın. IP sorusuna bütün adresleri aralarında boşlukla yazın, örneğin `203.0.113.10 203.0.113.20 203.0.113.30`.
Sonrasında sunucuya **yalnız bu yerlerden** girilir ve yayın yapılır; evden girilemez. Site ise her yerden açılır.
Yeni bir yer açılırsa betiği yeniden çalıştırın: izinli adresleri gösterir, `Eklenecek yeni sabit IP adresleri` sorusuna yalnız yenisini yazarsınız.
```bash
sudo bash /root/deploy/server-setup.sh
```
Görmeniz gereken: `Ayar dosyası zaten var, değiştirilmeyecek`, sonunda `KURULUM TAMAM`.
IP yazdıysanız `SSH artık yalnız şu adreslere açık: ...` görünür. Listede bütün yerleriniz olmalı.
`bağlantınız ... adresinden gelmiyor` uyarısı çıkarsa **Enter** ile atlayın ve IP'yi kontrol edin.
```bash
sudo ufw show added
```
Görmeniz gereken (ufw: güvenlik duvarı): 80 ve 443 kuralları; her sabit adres için bir `ufw allow from IP to any port 22 proto tcp ...` satırı ve herkese açık 22 kuralı yok.
Kapatmadan önce yeni bir pencereden girmeyi yine deneyin.
## 4. İlk yayın ve ilk giriş
Yayın: uygulamanın derlenip sunucuya konması. Git Bash'te, proje klasöründe:
```bash
deploy/publish.sh root@SUNUCU_IP
```
Görmeniz gereken: `Derleniyor`, `Paketleniyor`, `Sunucuya gönderiliyor`, ... `YAYIN TAMAM: ... çalışıyor.` ve `YAYIN BAŞARILI`.
`Uygulama durduruluyor` yazısından sonra Ctrl-C'ye basmayın.

Adresi her seferinde yazmamak için `deploy/publish.env` dosyasına `OTOMASYON_SSH="root@SUNUCU_IP"` satırını koyabilirsiniz.
`MASAÜSTÜ PAKETİ YOK` satırı yayını durdurmaz; masaüstü programını istediğinizde 8. bölümdeki adımları yapın.

İlk yöneticinin parolasını okuyun (sunucuda):
```bash
sudo cat /root/otomasyon-ilk-giris.txt
```
Görmeniz gereken: adres, kullanıcı adı, parola.

1. **İlk girişi dükkandaki kendi bilgisayarınızdan yapın.** İlk yönetici cihazı kendiliğinden onaylanır, "bilgisayar" sayılır ve herkese açık olur (cihaz: tarayıcı ya da telefon kaydı).
2. `https://stok.firma.com.tr` açılır; adres çubuğunda kilit işareti olmalı.
3. **Kullanıcılar** ekranında kendi satırınızda **Şifre sıfırla** ile yeni şifre verin (en az 8 karakter, bir rakam, bir küçük harf). Yeniden girin.
4. Parola dosyasını silin:
```bash
sudo rm /root/otomasyon-ilk-giris.txt
```
Görmeniz gereken: hata yazmaz.

Site açılmıyorsa A kaydını kontrol edin (Git Bash):
```bash
nslookup stok.firma.com.tr
```
Görmeniz gereken: `SUNUCU_IP`. Kayıt düzelince sertifika (kilit işareti) kendiliğinden alınır.
## 5. Yedek
Her gece 02:00'de veritabanı, oturum anahtarları ve ayarlar şifrelenir. Sunucuda 7 gün, dışarıda 30 gün durur.
Hedef ayarlanana kadar yedek **yalnız sunucudadır**.

Hedef olarak **Google Drive** seçildi (2027-01-01). Arşiv Drive'a şifreli gider; Google içini okuyamaz.

### Google Drive'ı hazırlayın (bir kez, bilgisayarda)
Yalnız yedek için ayrı bir Google hesabı açmanız iyi olur; iki adımlı doğrulamayı açın.
rclone'un ortak Google kimliği kaldırıldığı için kendinize bir kimlik (client ID) açarsınız:
1. `console.cloud.google.com` adresine o hesapla girin, yeni bir proje açın.
2. **Google Drive API**'yi etkinleştirin.
3. OAuth izin ekranını **External** olarak doldurun ve uygulamayı **yayımlayın** (Publish app / In production). "Testing" durumunda bırakılırsa izin yaklaşık bir haftada düşer ve yedek durur.
4. **Credentials** › OAuth client ID › **Desktop app** açın. Client ID ve Client secret değerlerini parola yöneticisine yazın; yeni sunucuda da gerekir.

Google ekranlarının adları zamanla değişebilir. Güncel anlatım: `rclone.org/drive` sayfasında "Making your own client_id".

### Hedefi tanımlayın (rclone: dosyayı dışarı gönderen araç)
Google'ın izin sayfası sizin tarayıcınızda açılsın diye sunucuya bir tünelle girin. Git Bash'te:
```bash
ssh -L localhost:53682:localhost:53682 root@SUNUCU_IP
```
Görmeniz gereken: `root@...:~#`. Pencereyi açık bırakın ve orada:
```bash
sudo rclone config --config /etc/otomasyon/rclone.conf
```
Görmeniz gereken: rclone'un İngilizce menüsü. Sırayla:
1. `n` (yeni), ad `yedek`, tür `drive`
2. `client_id` ve `client_secret`: yukarıda aldığınız değerler
3. `scope`: `drive.file` (rclone yalnız kendi koyduğu dosyaları görür)
4. `service_account_file` ve gelişmiş ayarlar: Enter / `n`
5. "Use web browser to automatically authenticate": `y`. Yazılan `http://127.0.0.1:53682/...` adresini bilgisayarınızın tarayıcısına yapıştırın, yedek hesabıyla girip izin verin. "Doğrulanmamış uygulama" uyarısı normaldir; uygulama sizindir.
6. Shared Drive: `n`; onay `y`; çıkış `q`

FTP ya da SFTP de kullanılabilir (tür `ftp` / `sftp`; adres, kullanıcı, parola). Sunucunun kendi diskini gösteren türler kabul edilmez.
```bash
sudo nano /etc/otomasyon/backup.env
```
Görmeniz gereken: düzenleyici açılır. `BACKUP_REMOTE="yedek:otomasyon"` yazın. Ctrl-O, Enter (kaydet), Ctrl-X (çık).
Eşittir işaretinin çevresinde boşluk bırakmayın.

**İzleme adresi.** "Beklediğim çağrı gelmedi" diye e-posta atan bir izleme servisinde günlük bir kontrol açın.
Verdiği adresi aynı dosyada `BACKUP_PING_URL="..."` satırına yazın. Adresi kimseyle paylaşmayın.

**İlk yedek:**
```bash
sudo otomasyon-backup
```
Görmeniz gereken: `Arşiv hazır: ...`, `Sunucu dışına gönderildi: ...`, `Yedek tamamlandı.` İzleme servisinde bir çağrı görünür.
Dosyayı bir de **başka bir bilgisayardan** Drive'daki `otomasyon` klasöründe görün.

**Deneme geri yüklemesi** (canlı veriye dokunmaz):
```bash
sudo otomasyon-restore --from-remote latest
```
Görmeniz gereken: özel anahtar istenir (yapıştırın, görünmez, Enter); sonra `DENEME BAŞARILI: ...` ve `Canlı veritabanına dokunulmadı.`
Ayda bir yineleyin.
## 6. Prova (gerçek veriden önce, uydurma veriyle)
Önce **boş sistemin yedeğini** alın. Provadan sonra buna döneceksiniz.
```bash
sudo otomasyon-backup
```
Görmeniz gereken: `Arşiv hazır: ... otomasyon-TARIH-SAAT.tar.gz.age`. **Bu adı kağıda yazın.**

- [ ] 3. bölümdeki kurulum ve ikinci çalıştırma hatasız bitti.
- [ ] Uydurma birkaç kategori, lokasyon, kart, raf ve stok hareketi girildi.
- [ ] İkinci bir yayın yapıldı. `Uygulama durduruluyor` yazısından sonra internet kablosunu çekin; birkaç dakika sonra site açılmalı.
- [ ] Yedek hedefte görüldü; `--from-remote latest` denemesi başarılı.
- [ ] Sunucu yeniden başlatıldı (aşağıdaki `reboot`): birkaç dakikada site kendiliğinden açıldı, oturum düşmedi.
- [ ] Yeniden başlatmadan sonra SSH anahtarla giriyor, parola kabul etmiyor.
- [ ] İkinci cihaz (telefon) onaylandı; bir cihazdaki stok değişikliği ötekine geldi.
- [ ] iPhone kamerasıyla bir kod okundu.
- [ ] `sudo otomasyon-admin status` ve `reset-password` (10. bölüm) klavyeyle denendi.
- [ ] Geliştiriciden bilerek başarısız bir yayın denemesi istendi; eski sürüm çalışmaya devam etti.
- [ ] Ertesi sabah yedek durumu başarılı ve zamanlayıcı listede.

Yeniden başlatma (sunucuda):
```bash
sudo reboot
```
Görmeniz gereken: bağlantı kapanır.

Ertesi sabah:
```bash
sudo otomasyon-backup --status
```
Görmeniz gereken: `Son yedek başarılı ve sunucu dışına gönderildi.`
```bash
systemctl list-timers
```
Görmeniz gereken: listede `otomasyon-backup.timer`.

**Provayı silin** (bu aynı zamanda gerçek geri yükleme denemesidir):
```bash
sudo otomasyon-restore --real otomasyon-TARIH-SAAT.tar.gz.age
```
Görmeniz gereken: özel anahtar istenir, sonra `Onaylamak için sitenin adresini yazın`; en sonda `GERİ YÜKLENDİ ve uygulama çalışıyor.`
`Arşiv bulunamadı` derse (yerel kopya silinmişse) `--real` sözcüğünden sonra `--from-remote` ekleyin.
Uydurma kayıtların gittiğini ekranda kontrol edin.
## 7. Canlıya geçiş
Önce kontrol:

- [ ] Açılış Excel'i **güncel** haliyle yeniden alındı.
- [ ] Kayış satırları kayış kategorisinde yazılı. Başka kategorideki `SPC 5300 Lw`, ikinci bir kart açar.
- [ ] Dosyada deneme ya da örnek satır yok.

Açılış sırası:

1. **Kategoriler & Özellik Şablonları**, **Birimler**, **Lokasyonlar**, **Muhafaza Durumları** tanımlanır.
2. **Ek Kod Sözlüğü** yüklenir (**Excel İçe Aktar** ekranı). Gereken kart, cari ve raf dosyaları da buradan yüklenir.
3. Yedek alın:
```bash
sudo otomasyon-backup
```
Görmeniz gereken: `Yedek tamamlandı.`

4. **Excel İçe Aktar** › şablon **Açılış stoğu** › **Dene**. Hata raporunu düzeltip yineleyin.
5. **Onayla ve yaz**. Bitene kadar sayfadan ayrılmayın.
6. **Raf Sayımı** › **Sayılmamış raflar** ile doğrulayın. Excel toplamı = **Stok Durumu** toplamı = sayım olmalı.

Açılış bir kart ve raf için **bir kez** yazılır. Yanlışı Raf Sayımı ile (gerekçe "Açılış stoğundaki hata"), eksiği **Stok Giriş** › Düzeltme girişi ile düzeltin.
Açık ayırma, sipariş ve yoldaki mal açılıştan sonra belge olarak girilir.
**Roller**'de: hareket geri alma yetkisi kimde olacak.
### Satış personelinin depoyu görmesi
**Kullanıcılar** ekranında her satışçının satırında **Lokasyon erişimi** düğmesine basın:
- Kendi mağazası: **İşlem**
- Depo: **Görüntüle**

Böylece depodaki stoğu görür ve "Depodan getir" ile mal isteyebilir; depoda stok hareketi yapamaz. Yeni işe başlayan her satışçı için de yapılır.
### Personelin yalnız işyerinden girmesi (isteğe bağlı)
1. **Lokasyonlar** ekranında her mağaza ve deponun **İzinli IP aralıkları** kutusuna kendi sabit IP adresini yazın.
2. **Kullanıcılar** ekranında yalnız işyerinden girecek kişiyi düzenleyip "Yalnızca işyeri ağından giriş yapabilir" kutusunu işaretleyin.
3. O kişi bütün işyerlerinden girebilir; mobil internetten giremez. Telefonu işyerinin Wi-Fi'ına bağlı olmalı.
4. **Kendinizi ve ikinci yöneticiyi işaretlemeyin.** Yanlış bir adres sizi dışarıda bırakabilir (çözümü 10. bölümde).
### Cihazlar ve iPhone
- Yeni cihazda kullanıcı girer, `Cihaz onay bekliyor` görür. Siz **Cihazlar** › **Onayla**: ad, tür (Telefon/Bilgisayar), kimler kullanacak.
- Sonra o cihazda **Onaylandı, tekrar dene**.
- iPhone'da Safari'de siteyi açın › Paylaş › **Ana Ekrana Ekle**.
- **Ana ekrandaki uygulama ayrı bir cihazdır.** Onu da onaylayın (tür Telefon). Kamera izni yeniden sorulabilir.
- **Ana ekran simgesi, Firma Bilgileri'ne yüklenen logoyu izlemez.** Değişmesi için logo dosyasını sonraki yayın için verin; yayından sonra uygulamayı ana ekrandan silip yeniden ekleyin.
- Kaybolan telefonu **Cihazlar** › **İptal et** ile kapatın.
## 8. Gündelik işler
### Yeni sürüm yayınlamak
Sakin bir saatte; uygulama kısa süre kapanır. SSMS açıksa kapatın. Git Bash'te, proje klasöründe:
```bash
deploy/publish.sh root@SUNUCU_IP
```
Görmeniz gereken: `YAYIN BAŞARILI`. Açık ekranlarda **Yeni sürüm hazır · Yenile** çıkar; herkes **Yenile**'ye basmalı.

- `Kaydedilmemiş ... değişiklik var` ya da `GitHub'a gönderilmemiş kayıt var`: geliştiriciye yaptırın.
- `Sürümün zamanı ... tutmuyor`: bilgisayarın saatini ve saat dilimini düzeltin.
- Çok uzun süren bir güncellemede sonuna `--wait 1200` (saniye) ekleyin.
- Yayın, sunucudaki kurulum ve yedek betiklerini güncellemez. Onlar değişirse `scp` ve `server-setup.sh` yinelenir.
### Masaüstü programını yayınlamak
Ayrı bir komutu yoktur: `deploy/publish.sh` programın paketini de hazırlar ve sürüme koyar. Kurulu programlar yeni sürümü kendileri alır.
Yalnız **bir kez**, yayın yaptığınız bilgisayarda, paketi imzalayan anahtarı oluşturun:
```bash
deploy/masaustu-paket.sh --anahtar-olustur
```
Görmeniz gereken: `İMZA ANAHTARI OLUŞTURULDU.` ve iki iş. İkisini de yapın: açık yarısını GitHub'a gönderin, özel yarısını USB belleğe kopyalayın.
`HATA: Anahtar zaten var` derse yapılacak bir şey yoktur. `Şimdi iki iş var` derse, önünde ne yazarsa yazsın ikisini de yapın.

`deploy/publish.env` dosyasına sitenin adresini de yazın; yazmazsanız program her bilgisayarda ilk açılışta adresi sorar:
```
OTOMASYON_ADRES="https://stok.firma.com.tr"
```
Sonra her zamanki gibi yayınlayın.
Görmeniz gereken: `Masaüstü paketi hazır: sürüm ...`, sonunda `YAYIN BAŞARILI`. Kurulum dosyası `https://stok.firma.com.tr/masaustu/` adresinden iner.

**İndirdiğiniz kurulum dosyasını, denetlemeden hiçbir bilgisayarda açmayın** (ilk kurulumda da onarımda da). İmza yalnız güncellemeleri korur; sunucuyu ele geçiren biri kurulum dosyasını değiştirebilir. Yayın ekranındaki `Kurulum dosyasının SHA-256 özeti: ...` satırını saklayın. Dosyayı yayın yaptığınız bilgisayarda indirin ve orada, Git Bash'te denetleyin:
```bash
sha256sum ~/Downloads/Otomasyon-Kurulum.exe
```
Görmeniz gereken: sakladığınız satırdaki değerin aynısı. Aynıysa dosyayı USB bellekle öteki bilgisayarlara taşıyın. Farklıysa açmayın, geliştiriciye haber verin.

- Gönderilen dosya yaklaşık 60 MB'tan 215 MB'a çıkar. Yükleme hızınız 5 Mbit/s ise 6 dakika, 20 Mbit/s ise 1,5 dakika sürer. İlk seferinde bilgisayarınız ayrıca 250 MB indirir.
- `No signing parameters provided` uyarısı beklenir: programın satın alınmış bir Windows sertifikası yoktur.
- Sonuna `--web-only` eklerseniz paket hazırlanmaz, kurulu programlar eski sürümde kalır. Yalnız paket hazırlanamıyorsa ve web'in yayını bekleyemiyorsa kullanın.
- Sunucu, masaüstü programından önce kurulduysa `scp` ve `server-setup.sh` bir kez yinelenir (3. bölüm). Yoksa `--web-only` ile yapılan yayında paket sunucudan kalkar.
### Dün geceki yedek iyi mi?
```bash
sudo otomasyon-backup --status
```
Görmeniz gereken: `Son yedek başarılı ve sunucu dışına gönderildi.`
`BAŞARISIZ`, `YALNIZ BU SUNUCUDA` ya da `bir günden eski` görürseniz ilgilenin. Ayrıntı:
```bash
sudo journalctl -u otomasyon-backup.service -n 50
```
Görmeniz gereken: son yedeğin satırları (günlük); `HATA:` satırı adımı söyler.

Zamanlanmış silme işi açarsanız saati 02:00'den **sonra** olsun.
### Güncellemeler
Güvenlik güncellemeleri kendiliğinden kurulur; gerekirse sunucu 04:30'da yeniden başlar.
**SQL Server (veritabanı programı) elle güncellenir**, akşam. Önce yedek:
```bash
sudo otomasyon-backup
```
Görmeniz gereken: `Yedek tamamlandı.` Sonra:
```bash
sudo apt-get update && sudo apt-get install mssql-server
```
Görmeniz gereken: `[Y/n]` sorusu gelirse `Y`; hata satırı olmadan biter. Sonra siteyi açıp bakın.
### Veritabanına SSMS ile bakmak
SSMS: Microsoft'un veritabanı görüntüleme programı. SSH tüneli: kapalı kapıya SSH içinden giden yol.
Git Bash'te, pencereyi açık bırakın (sabit IP kuralı varsa işyerinden):
```bash
ssh -N -L 14330:127.0.0.1:1433 root@SUNUCU_IP
```
Görmeniz gereken: hiçbir şey yazmaz, pencere bekler.

Parolayı sunucuda okuyun:
```bash
sudo cat /etc/otomasyon/sa.password
```
Görmeniz gereken: uzun bir parola (satırın başındaki kısım; `root@` yazısı parolaya dahil değil).

SSMS'te: Server name `127.0.0.1,14330`, SQL Server Authentication, login `sa`, "Trust server certificate" işaretli.
**Yalnız bakın; veri değiştirmeyin.** İşiniz bitince SSMS'i ve tünel penceresini kapatın.
## 9. Sunucu yeniden başlayınca yanıt vermiyor
Birkaç dakika bekleyin; veritabanı geç açılabilir. Sonra sunucuda:
```bash
sudo systemctl status otomasyon mssql-server caddy
```
Görmeniz gereken: üçünde de `active (running)`. Çıkmak için `q`.
```bash
sudo journalctl -u otomasyon -n 100
```
Görmeniz gereken: hatanın nedeni. Geliştiriciye bu satırları gönderin (parola içeren satır varsa silin).
`Veritabanı daha yeni bir sürümün` yazıyorsa eski bir sürüm açılmaya çalışıyordur: yeni sürümü yeniden yayınlayın ya da o güncellemeden önceki yedeğe dönün (12. bölüm).
```bash
df -h
```
Görmeniz gereken: `/` satırında boş yer. `100%` ise disk dolmuştur.

Uygulama **bilerek durdurulduysa** (yayın ya da geri yükleme yarım kaldıysa) kendiliğinden açılmaz. O işi tamamlayın (yeniden yayın ya da geri yükleme).
SSH de yanıt vermiyorsa sağlayıcının panelinden konsolu açın.
## 10. Kimse giriş yapamıyor
Önce durumu görün (yalnız yöneticiler için):
```bash
sudo otomasyon-admin status
```
Görmeniz gereken: `Yöneticiler:` (aktif, PASİF, kilitli, yalnız işyeri ağından) ve cihaz listeleri, her cihazın uzun numarasıyla.

**Cihaz onay bekliyor** (oturum anahtarları kaybolduysa herkeste olur): yönetici adıyla bir kez girmeyi deneyin, `status` ile numarayı bulun.
Telefon için `--kind phone`, bilgisayar için `--kind desktop`, `status` cihazın yanında "masaüstü uygulaması" diyorsa `--kind app`:
```bash
sudo otomasyon-admin approve-device CIHAZ_NO --kind desktop
```
Görmeniz gereken: `... olarak, yalnız KULLANICI için onaylandı.` Diğer cihazları **Cihazlar** ekranından açın, eskileri iptal edin.
Cihaz daha önce iptal edilmişse ya da başkası için onaylıysa komut reddeder: tarayıcının **gizli penceresinden** girip yeniden deneyin.

**Yöneticiler yalnız işyeri ağına kısıtlı:**
```bash
sudo otomasyon-admin clear-work-network KULLANICI
```
Görmeniz gereken: `KULLANICI artık her ağdan giriş yapabilir.`

**Kilitli** (5 hatalı deneme; 15 dakikada kendi açılır) **ya da pasif:**
```bash
sudo otomasyon-admin activate KULLANICI
```
Görmeniz gereken: `KULLANICI aktif ve kilidi açık.` Onaylı olmayan tarayıcıdaysanız 15 dakika bekleyin.

**Parola unutuldu:**
```bash
sudo otomasyon-admin reset-password KULLANICI
```
Görmeniz gereken: yeni şifre iki kez sorulur, sonra `şifresi değişti; açık oturumları kapandı.`
**Biri şifre mi deniyor?** Başarısız girişler kullanıcı adı ve adresle yazılır:
```bash
sudo journalctl -u otomasyon --since today | grep "Başarısız giriş"
```
Görmeniz gereken: hiç satır yoksa deneme yoktur. Tanımadığınız adresler çoksa geliştiriciye gösterin.
Yabancı denemeler onaylı cihazlarınızı kilitlemez; yalnız yeni bir tarayıcıdan ilk giriş 15 dakikaya kadar bekleyebilir.
## 11. Yayın başarısız oldu
Ekrandaki son satırları okuyun; ne yapılacağını söyler.

- `Masaüstü paketi hazırlanamadı`: sunucuya hiçbir şey gönderilmedi; nedeni üstündeki satırlardadır.
- `özel yarısı bu bilgisayarda yok`: USB bellekteki `masaustu-imza.pem` dosyasını ekranda yazan yere kopyalayın ve yeniden yayınlayın.
- `Dosya sunucuya gönderilemedi`: sunucuda çalışan sürüm değişmedi. İnternet bağlantınızı denetleyip yeniden yayınlayın.
- `ESKİ SÜRÜM ÇALIŞIYOR`: işiniz sürer. Geliştiriciye günlüğü gönderin.
- `Bağlantı koptu`: birkaç dakika sonra siteyi açın; açılmıyorsa yeniden yayınlayın.
- `Uygulama DURDURULMUŞ bırakıldı`: önce düzeltilmiş sürümü yayınlatın. Olmuyorsa ekrandaki `sudo otomasyon-restore --real --release ...` komutunu **aynen** çalıştırın. O yedekten sonra girilenler silinir.
## 12. Gerçek geri yükleme
Dikkat: yedekten sonra girilen **her şey** (hareket, sipariş, sayım) silinir. Özel anahtar gerekir.
En yeni yedek için:
```bash
sudo otomasyon-restore --real latest
```
Görmeniz gereken: önce deneme yapılır, sonra site adresi sorulur, sonda `GERİ YÜKLENDİ` ve eski duruma dönüş komutu. O komutu saklayın.
`latest` yerine belirli bir dosya adı da yazabilirsiniz. `Doğru sürümle: ...` derse yazdığı komutu kullanın.

**Sunucu tamamen kaybolduysa:**

1. Yeni VPS alın; DNS A kaydını yeni IP'ye çevirin.
2. 2 ve 3. bölümü yapın. Açık anahtar sorusuna not ettiğiniz `age1...` satırını yazın.
3. 5. bölümdeki hedefi yeniden tanımlayın.
4. Geri yükleyin:
```bash
sudo otomasyon-restore --real --from-remote latest
```
Görmeniz gereken: `GERİ YÜKLENDİ. Bu sunucuda henüz yayın yok`.

5. Yayınlayın (`deploy/publish.sh`). Eski ayar dosyaları kendiliğinden geri gelmez; yedeğin içinde durur.
## 13. SSH bana kapandı
Önce öteki yerlerden birinden deneyin: bir mağazanın adresi değiştiyse depodan girebilirsiniz.
En sık neden: IP adresi değişti. Hiçbir yerden girilemiyorsa sağlayıcının **konsolundan** kullanıcı adı ve parolayla girin.
```bash
sudo ufw disable
```
Görmeniz gereken: güvenlik duvarının kapatıldığı yazar.

SSH anahtarınız kaybolduysa parolayla girişi de açın:
```bash
sudo rm /etc/ssh/sshd_config.d/10-otomasyon.conf ; sudo systemctl restart ssh
```
Görmeniz gereken: hata yazmaz. Sonra yeni anahtarla 2. bölümü yapın.

Artık SSH ile girin. Eski IP'yi görün:
```bash
sudo ufw show added
```
Görmeniz gereken: kurallar; `from` sözcüğünden sonraki adres eski IP'dir.

Yeni IP'yi tanıtın, eskisini silin:
```bash
sudo ufw allow proto tcp from YENI_IP to any port 22
```
Görmeniz gereken: `Rules updated` gibi bir satır.
```bash
sudo ufw delete allow proto tcp from ESKI_IP to any port 22
```
Görmeniz gereken: kuralın silindiği yazar.

Sonra **duvarı mutlaka yeniden açın**: kurulumu yineleyin.
```bash
sudo bash /root/deploy/server-setup.sh
```
Görmeniz gereken: `KURULUM TAMAM`.

## 14. Teklif ve müşteri takibi: bir kez yapılacaklar
Bunları sunucuda değil, programın kendisinde, yönetici olarak yaparsınız. Hepsi sonradan değiştirilebilir.

- [ ] **Firma Bilgileri** (menüde Sistem altında): firma adı, adres, telefon, e-posta, web adresi, vergi dairesi ve numarası. Logoyu buradan yükleyin (PNG ya da JPEG resim, en çok 1 MB). Ad boş bırakılamaz. Bunlar teklif belgesinde görünür.
- [ ] **Teklif Ayarları** (Sistem altında): teklifin kaç gün geçerli olacağı, KDV oranı, ödeme ve teslim koşulu, teklifin altına yazılacak genel koşullar ve banka bilgileri. **Örnek PDF'i gör** ile nasıl çıkacağına bakın, sonra **Kaydet**.
- [ ] **Genel Kur** (Sistem altında): dolar ve euro kurunu girin. Bunu her gün yenilerseniz herkes aynı kuru görür. Kur kendiliğinden yazılmaz; **Kullan** düğmesine basan ya da kendisi yazan kaydeder.
- [ ] **İskontolar**: indirim vereceğiniz her müşteri için **Cari Kartlar** listesinde firmanın adına basın, sayfasındaki **İskontolar** bölümünde **İskontoları düzenle** deyin. Genel bir yüzde yazın; isterseniz belli bir marka ya da kategori için ayrı yüzde ekleyin. Teklife ürün koyunca yüzde kendiliğinden gelir, isterseniz satırda değiştirirsiniz. Önceden yazılmış teklifler değişmez.
- [ ] **Yetkiler**: aşağıya bakın.

### Kim neyi görür
Bu yenilik programa ilk geldiğinde, hazır görevlere aşağıdaki yetkiler kendiliğinden verilir:

| Görev | Kendiliğinden gelen |
|---|---|
| **Satış Personeli** | İlgili kişileri ve görüşme notlarını görme ve yazma; teklif görme ve yazma |
| **Şube Sorumlusu** | Satış Personeli'ninkiler; ayrıca teklif listesini Excel'e aktarma, **Müşteri İskontoları** ve **Teklif Ayarları** |
| **Depo Personeli** | Bunlardan hiçbiri |
| **Yönetici** | Hepsi, ayrıca **Firma Bilgileri** ve **Genel Kur** |

**Sizin kendi oluşturduğunuz görevlere hiçbiri kendiliğinden verilmez.** **Roller & İzinler** ekranında o görevi seçip gerekenleri tek tek işaretleyin. Bir kişiye özel vermek için **Kişisel İzinler** ekranını kullanın. Hazır görevlerden bir yetkiyi kaldırırsanız program onu geri vermez.

Teklifle ilgili işlerde ek yetkiler de gerekir (Satış Personeli ve Şube Sorumlusu'nda hazırdır):
- Teklif yazmak için ürünleri ve müşterileri görebilmek.
- Teklif dosyasını (PDF) açmak için müşterinin ayrıntılarını (adres, telefon) görebilmek.
- Teklifi siparişe çevirmek için sipariş açma, satış fiyatını görme, raf ve ürün görme.
