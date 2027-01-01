# 07 – Dosyalar ve PDF

Status: ready-for-agent
Blocked by: 05

## Kapsam

- Excel ve PDF "indir" için kaydetme penceresi (`IFileDownloader` uyarlaması).
- "PDF aç" için uygulama içinde görüntüleyici.
- Firma logosu masaüstünde de görünür.
- Olağan yazdırma penceresi: kâğıt sayfalarının "Yazdır"ı ve PDF sekmesinin ince çubuğundaki "Yazdır" ile "Kaydet" (`../spec.md` "Yazdırma").

## Kabul ölçütleri

- [ ] "İndir" kaydetme penceresini açar ve dosyayı doğru adla yazar.
- [ ] "PDF aç" dosyayı uygulama içinde gösterir; dış tarayıcı açılmaz.
- [ ] Logo üst çubukta ve A4 kâğıtlarda görünür.
- [ ] Uygulama stok verisini kendiliğinden diske yazmaz; yalnız kullanıcının kaydettiği dosya kalır.
- [ ] PDF bellekten gösterilir ve basılır, diskte dosya oluşmaz; olmuyorsa rapor nedenini söyler.
- [ ] Her kâğıt sayfası bir sekmeden olağan yazdırma penceresini açar.
- [ ] Kâğıt web'dekiyle aynıdır (0,5 mm).
- [ ] Her basışta A4'ü yeniden ayarlamak gerekmez.
- [ ] Pencere açıkken sekme ya da kullanıcı değiştirmek, oturumun bitmesi, sekmeyi kapatmak ve programı kapatmak çalışır; kilitli bir çalışma alanından hiçbir şey görünür kalmaz.
- [ ] PDF sekmesinde "Yazdır" olağan yazdırma penceresini açar, "Kaydet" dosyayı kaydeder.

## Notlar

- Bugünkü logo adresi görelidir ve `<img>` token gönderemez; masaüstünde logo kendiliğinden görünmez (`arastirma-calisma-ortami.md` §5). Çözüm `../spec.md`'nin Dosyalar bölümündedir.
