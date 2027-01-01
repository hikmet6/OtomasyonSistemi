# 06 – Yazdırma

Status: ready-for-agent
Blocked by: 03, 05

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

## Notlar

- Gerçek yazıcıda (Epson L3250) deneme sahiptedir.
