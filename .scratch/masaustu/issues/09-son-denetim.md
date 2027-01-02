# 09 – Son denetim

Status: ready-for-agent
Blocked by: 01, 02, 03, 04, 05, 07, 08

## Kapsam

- Güvenlik incelemesi.
- Bu Windows 11 bilgisayarda verinin bir kopyasıyla uçtan uca deneme; geliştirme veritabanına dokunulmaz.
- Yönetim rehberine (`docs/yonetim-rehberi.md`) Türkçe masaüstü bölümü.
- Kapanış listesi: denenmeyenler, bilinen sınırlar, sahipte kalanlar.

## Kabul ölçütleri

- [ ] Bütün test paketi yeşildir.
- [ ] Güvenlik incelemesinin bulguları kapatılmış ya da yazılmıştır.
- [ ] Giriş, sekmeler, kullanıcı değiştirme, yazdırma, dosyalar ve güncelleme bu bilgisayarda yürür.
- [ ] Rehberde kurulum (indirme adresi, imzasız program uyarısı ve Smart App Control denetimiyle), cihaz onayı, güncelleme, imza anahtarı ve yedeği anlatılır.
- [ ] Rehberde yazdırma da anlatılır: Epson, Windows'un varsayılan yazıcısı yapılır; kâğıt A4, ölçek %100. "Windows'un varsayılan yazıcımı yönetmesine izin ver" açıksa son kullanılan yazıcı varsayılan olur; rehber bunu da söyler.
- [ ] Rehberde işten ayrılma da anlatılır: kişi pasife alınır; kullandığı cihazlar iptal edilir ve yeni cihaz olarak yeniden kaydedilip onaylanır (tarayıcıda çerezler, uygulamada cihaz token'ı silinir). Kopyalanmış bir cihaz token'ının ya da cihaz çerezinin süresi dolmaz; eski kayıt yeniden onaylanırsa kopya yine geçer.
- [ ] İki Windows 10 bilgisayar, Epson L3250, gerçek sunucu ve Smart App Control denetimi kapanış listesindedir.
- [ ] `../spec.md`, ADR 0034, 0035, 0036, 0037 ve `GLOSSARY.md` uygulamayla uyuşur.
- [ ] Denemede kullanılan sanal yazıcı, bağlantı noktası ve klasörü bu bilgisayardan kaldırılmıştır; varsayılan yazıcı denemeden önceki gibidir.

## Comments

- 2027-01-02: Yönetim rehberindeki masaüstü bölümü (15. bölüm) ve şartname ile ADR'lerin uyumu yazıldı. Maddenin kalanı bu adımda yapılmadı.
