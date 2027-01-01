# 06 – Pencere sormadan yazdırma

Status: needs-triage
Sahip 2027-01-01'de sonraya bıraktı: "Yazdırda ekstra pencere açılmama görevini daha sonraya bırakabiliriz."
Blocked by: 03, 05, 07

## Kapsam

- `Web.Ui`'de `IPagePrinter`: tarayıcıda `print`, masaüstünde pencere sormadan.
- Ayarlar'da yazıcı seçimi; durum çubuğunda yazıcı. Kâğıt A4'tür: bütün kâğıt sayfaları A4'e göre hazırlanır.
- Teslim fişi, sevk fişi, toplama listesi, dağıtım listesi, raflama listesi, raf etiketleri.
- Yazdırma yöntemi ve ayarları ADR 0037'dedir.

## Kabul ölçütleri

- [ ] Web'de "Yazdır" eskisi gibi çalışır.
- [ ] Masaüstünde bütün kâğıt sayfaları seçili yazıcıya pencere sormadan gider.
- [ ] Yazıcı seçilmemişse ya da basılamazsa sade bir söz, "Yazıcı seç" düğmesi ve "Pencereyle yazdır" çıkar.
- [ ] Seçili yazıcı bilgisayarda yoksa söylenir ve başka yazıcı istenir; varsayılan yazıcıya basılmaz.
- [ ] Sonuç sözle söylenir: "yazıcıya gönderildi"; "çıktı" denmez.
- [ ] Her basışta bir kopya çıkar. Başka yazıcı ya da birden çok kopya için "Pencereyle yazdır" her zaman bulunur (sayfadaki "Yazdır" düğmesinin yanındaki küçük okta), yalnız hatadan sonra değil. Web'de bu ok yoktur.
- [ ] Ayarlar'daki "Deneme sayfası bas", ölçüsü bilinen bir sayfa basar; sahip Epson'ın ölçeğini onunla ölçer.
- [ ] Etiket sayfasının "Yazdırma penceresinde: Kağıt A4…" uyarısı pencere açılmayan yerde o yere uyan bir söze döner; web'de değişmez.
- [ ] Teklifin kendi "Yazdır" düğmesi yalnız dosyanın pencere sormadan yazıcıya gidebildiği yerde görünür; web'de yoktur. PDF bellekten, gizli ve düz bir web view'da açılıp basılır. Kanıtlanacak: gizliyken, bellekten, bütün sayfalarıyla, hiç boş çıkmadan, art arda 30 kez.

## `IPagePrinter`

- `AsksFirst`: basmadan önce bir pencere soruyor mu. Tarayıcıda evet, masaüstünde hayır.
- `PrintAsync(PaperSize paper)`: açık sayfayı kâğıda koyar ve sonucu kendisi söyler. Görev, iş bitince biter.
- `PrintWithWindowAsync()`: olağan yazdırma penceresi; yalnız `AsksFirst` hayır iken istenir. Pencere, sayfadaki olay bittikten sonra açılır, içinde değil.
- `PaperSize` milimetredir; `PaperSize.A4`.

## Sözler ve davranış

| Durum | Söz | Yanında |
|---|---|---|
| Yazıcı seçilmemiş | "Yazıcı seçilmemiş." | "Yazıcı seç" (Ayarlar'ın yazıcı bölümünü açar) |
| Seçili yazıcı Windows'un listesinde yok | "Seçili yazıcı bu bilgisayarda bulunamadı: <ad>." | "Yazıcı seç" |
| İş teslim edildi | "Yazıcıya gönderildi: <ad>" | |
| Yazıcı kullanılamıyor | "Yazıcıya ulaşılamadı: <ad>. Açık ve bağlı olduğuna bakın." | "Yeniden dene", "Pencereyle yazdır" |
| Başka her hata (nedeni günlüğe yazılır) | "Yazdırılamadı." | "Yeniden dene", "Pencereyle yazdır" |
| İş 30 saniyeden uzun sürdü | "Yazıcı hâlâ yanıt vermedi; yazıcının kendi penceresi açık kalmış olabilir." | |

- Söz, iş teslim edildikten sonra basılan sayfadaki bildirimlerde çıkar; kâğıda geçmez. Durum çubuğu bu sırada "Yazdırılıyor…" der, sonra sonucu yineler.
- Bir iş hiçbir zaman iki kez başlatılmaz; 30 saniyeyi aşan da.
- İşi süren sekmeyi kapatmak, çıkış yapmak ve programı kapatmak teslimi bekler, en çok 10 saniye.
- Bir kopya, ölçek 1, arka planlar açık, üst ve alt bilgi kapalı; kâğıt boyu her işte verilir (ADR 0037).
- Uzun sayfa (raflama listesi) birkaç kâğıda yayılır: sabit yükseklik ya da iç kaydırma kutusu onu kesmez.
- Etiket sayfasında pencere açılmayan yerdeki söz: "Yazdır, sayfayı seçili yazıcıya A4 ve %100 ölçekle gönderir." (rulo kipinde "etiket boyunda"); deneme baskısı öğüdü aynı kalır.

## Ayarlar'da yazıcı

- Bilgisayar başınadır. Windows'un yazıcıları listelenir, varsayılanı işaretlidir; kişi adına hiçbiri seçilmez.
- Liste arayüz iş parçacığının dışında ve süre sınırıyla okunur: yavaş bir ağ yazıcısı pencereyi dondurmaz.
- Kâğıt "A4" diye yazıyla söylenir, seçilmez. Seçili yazıcı A4 sunmuyorsa söylenir.
- Durum çubuğu seçili yazıcıyı ya da "Yazıcı seçilmemiş" gösterir; tıklanınca bu bölüm açılır.
- Deneme sayfasını program kendi üretir: 12 mm'de çerçeve; biri yatay biri dikey, çentikli 100 mm'lik iki çizgi ("Bu çizgi 100 mm olmalı"); 5 mm'de köşe işaretleri; gri bir alan; bütün Türkçe harflerin olduğu bir satır; yazıcı, bilgisayar, sürüm ve tarih. Altında, çizgi 100 mm değilse ne yapılacağı (Windows'ta yazıcının kendi ölçekleme ayarı) yazar.

## Nasıl kanıtlanır

- Her kâğıt sayfası, web'in A4 ve %100 ile bastığı kâğıtla ölçülerek karşılaştırılır; 0,5 mm'den büyük fark kusurdur.
- Yalnız deneme yazıcısına basılır (`../sorular.md` S92: yeniden evet gerekir). Her deneme baskısından sonra varsayılan yazıcı geri alınır.

## Hazır olan

İlk adım yerel `masaustu-yazdirma-dugmesi` dalında yazılıdır (commit `1f28cc5`, tabanı `148e744`): ortak `IPagePrinter`, `PrintButton.razor`, tarayıcı uyarlaması, 3 sayfa ve testler. Yazan, web'in 7 sayfasını tarayıcıda önce ve sonra karşılaştırdı, fark bulmadı. Bağımsız incelemeden geçmedi ve birleştirilmedi; devam eden önce inceler ve günceller.

Yazanın notları:

- Her host sekme başına bir `IPagePrinter` kaydetmelidir; yoksa düğmeli sayfalar çizilirken hata verir.
- Düğme, dönen görev bitene kadar kapalı kalır; görev iş bitince bitmelidir.
- Basmadan önce sayfaya bir gidiş dönüş yapılır, çünkü son değişiklik web view'a ulaşmamış olabilir.
- `PaperSize`, sayfanın kâğıtta durduğu haliyle kâğıttır.
- MudBlazor'ın menüleri, pencereleri ve bildirimleri `no-print` öğesinin içinde durmalıdır.

## Notlar

- Gerçek yazıcıda (Epson L3250) deneme sahiptedir.
