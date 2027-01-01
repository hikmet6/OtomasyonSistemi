# 08 – Kurulum ve güncelleme

Status: ready-for-agent
Blocked by: 05

## Kapsam

- ADR 0035.
- Velopack; `deploy/masaustu-paket.sh`, `deploy/publish.sh`, API host'unda `/masaustu/`.
- İmzalı akış dosyası; açılışta ve uygulama açıkken güncelleme.

## Kabul ölçütleri

- [ ] Kurulum yönetici istemez; WebView2 yoksa getirir.
- [ ] Paket kimliği, veri klasörü ve imza anahtarının yeri ADR 0035'teki gibidir.
- [ ] Ayarlar, cihaz token'ı, günlük ve WebView klasörü güncellemeden ve kaldırmadan sonra durur.
- [ ] Kurulum dosyası tarayıcıyla sunucunun `/masaustu/` adresinden iner; web sayfalarına bağlantı eklenmez.
- [ ] Sürüm yayın damgasındandır (ör. `2027.101.903`); uygulama sunucunun sürümünü alır.
- [ ] Sunucu eski sürüme dönünce uygulamanın da o sürüme indiği sınanır.
- [ ] İmzası yanlış akış ve özeti tutmayan paket reddedilir.
- [ ] Özel anahtar git'te ve sunucuda yoktur.
- [ ] Açılışta denetim en çok birkaç saniye bekletir.
- [ ] Uygulama açıkken yalnız "Yeni sürüm hazır · Yeniden başlat" şeridi çıkar; kendiliğinden yeniden başlamaz.
- [ ] Açık bir anahtarla yalnız web yayınlanır; sunucu derlemesi Windows istemez.
- [ ] Sunucu adresi pakette varsa ilk açılışta sorulmaz.

## Notlar

- Paket hazırlanırken ReadyToRun denenir. Deneme programında ölçülen: zip 75 yerine 86 MB, hızlı bir bilgisayarda açılış 0,1 sn erken.
