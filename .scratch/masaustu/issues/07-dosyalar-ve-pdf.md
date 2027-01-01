# 07 – Dosyalar ve PDF

Status: ready-for-agent
Blocked by: 05, 06

## Kapsam

- Excel ve PDF "indir" için kaydetme penceresi (`IFileDownloader` uyarlaması).
- "PDF aç" için uygulama içinde görüntüleyici.
- Teklif ekranındaki "Yazdır" düğmesi: PDF, 06'da seçilen yazıcıya basılır (ADR 0037).
- Firma logosu masaüstünde de görünür.

## Kabul ölçütleri

- [ ] "İndir" kaydetme penceresini açar ve dosyayı doğru adla yazar.
- [ ] "PDF aç" dosyayı uygulama içinde gösterir; dış tarayıcı açılmaz.
- [ ] Logo üst çubukta ve A4 kâğıtlarda görünür.
- [ ] Uygulama stok verisini kendiliğinden diske yazmaz; yalnız kullanıcının kaydettiği dosya kalır.
- [ ] Teklifin "Yazdır" düğmesi yalnız dosya basılabilen yerde görünür; web'de yoktur.
- [ ] PDF bellekten gösterilir ve basılır, diskte dosya oluşmaz; olmuyorsa rapor nedenini söyler.

## Notlar

- Bugünkü logo adresi görelidir ve `<img>` token gönderemez; masaüstünde logo kendiliğinden görünmez (`arastirma-calisma-ortami.md` §5). Çözüm `../spec.md`'nin Dosyalar bölümündedir.
