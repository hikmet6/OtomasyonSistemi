# 10 – Genel kur ve kur önerisi

Status: resolved
Blocked by: 09

## Kapsam

- Yönetici "Genel Kur" ekranında USD ve EUR için kuru elle girer; her giriş kim ve ne zaman bilgisiyle saklanır, en yenisi öneridir.
- Dövizli fiyatın kuru yazılan her yerde (sipariş, satış, satış fiyatı düzeltmesi, "Kur gir", teklifin bilgi kuru) öneri tarihiyle görünür; "Kullan" ile alınır, elle değiştirilebilir.
- En yeni kur bugünün değilse ekran bunu söyler.
- TCMB'den otomatik alma yoktur.

## Kabul ölçütleri

- [x] Kuru yalnız `Organization.Rates.Manage` izni olan yazar; başlangıçta yalnız Yönetici.
- [x] Yazılmış kur değişmez ve silinmez; geçmişi okunur.
- [x] Öneri kendiliğinden siparişe ya da satışa yazılmaz; kullanılmazsa satır "Kur yok" kalır.
- [x] "Kur gir" penceresi önerilen kurla açılır.
- [x] Bugünden eski kur uyarıyla görünür; hiç kur girilmemişse öneri görünmez.

## Kararlar

- Sahip (2027-01-01): "Kur için yönetici kullanıcı genel kur'u girsin . Önerilen kur olarak o baz alınsın. Sipariş ve teslimde o kur önerilsin istenirse elle değiştirilebilsin."
- S41 geçerlidir: bağlayıcı kur fatura gününün kurudur ve en sonda yazılır.
