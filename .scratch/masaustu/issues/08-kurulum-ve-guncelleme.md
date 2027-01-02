# 08 – Kurulum ve güncelleme

Status: ready-for-human
Blocked by: 05

## Kapsam

- ADR 0035.
- Velopack; `deploy/masaustu-paket.sh`, `deploy/publish.sh`, API host'unda `/masaustu/`.
- İmzalı akış dosyası; açılışta ve uygulama açıkken güncelleme.

## Kabul ölçütleri

- [ ] Kurulum yönetici istemez; WebView2 yoksa getirir.
- [ ] Paket kimliği, veri klasörü ve imza anahtarının yeri ADR 0035'teki gibidir.
- [ ] Ayarlar, cihaz token'ı, günlük ve WebView klasörü güncellemeden ve kaldırmadan sonra durur.
- [ ] Kurulum dosyası tarayıcıyla sunucunun `/masaustu/` adresinden iner; web sayfalarına bağlantı eklenmez. Web'i daha önce açmış bir tarayıcıda da iner (servis çalışanı bu adrese karışmaz).
- [ ] Sürüm yayın damgasındandır (ör. `2027.101.903`); uygulama sunucunun sürümünü alır.
- [ ] Sunucu eski sürüme dönünce uygulamanın da o sürüme indiği sınanır.
- [ ] İmzası yanlış akış ve özeti tutmayan paket reddedilir.
- [ ] Özel anahtar git'te ve sunucuda yoktur.
- [ ] Açılışta denetim en çok birkaç saniye bekletir.
- [ ] Uygulama açıkken yalnız "Yeni sürüm hazır · Yeniden başlat" şeridi çıkar; kendiliğinden yeniden başlamaz.
- [ ] `--web-only` ile yalnız web yayınlanır; sunucuda önceki sürümün paketi yerinde kalır. Sunucu derlemesi Windows istemez.
- [ ] İmza anahtarı henüz oluşturulmamışsa web bugünkü gibi yayınlanır ve betik paketin neden eksik olduğunu söyler. Anahtarı bir kez sahip oluşturur (`deploy/masaustu-paket.sh --anahtar-olustur`).
- [ ] Sunucu adresi pakette varsa ilk açılışta sorulmaz.

## Notlar

- Paket hazırlanırken ReadyToRun denenir. Deneme programında ölçülen: zip 75 yerine 86 MB, hızlı bir bilgisayarda açılış 0,1 sn erken.

## Comments

- 2027-01-02: Kod yapıldı, incelendi ve onarıldı. Gerçek kurulum denemesi (kurulum dosyası, `Update.exe`, kaldırma; bitmiş programın paketiyle) sahibin izniyle yapılacak ve henüz yapılmadı. Bu yüzden yukarıdaki kutular işaretli değildir.
- 2027-01-02 (sonra): Yapıldı ve bu Windows 11 bilgisayarda bitmiş programın paketiyle denendi (uydurma veri, `OtomasyonDeneme` kimliği; neyin görüldüğü ADR 0035'te). Kalan: sahibin ilk gerçek kurulumu. Denenmeyenler: kurulum dosyasına çift tıklayıp pencereleriyle kurmak; masaüstü ve Başlat menüsü simgeleri (deneme paketi simgesiz hazırlandı); SmartScreen ve Akıllı Uygulama Denetimi; Windows 10; yönetici olmayan bir hesap; gerçek sunucu ve `https`; uykudan uyanma. Yukarıdaki kutular tek tek işaretlenmedi.
