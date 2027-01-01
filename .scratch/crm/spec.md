# CRM

## Amaç

Firmanın ilgili kişileri ve görüşmeleri kayıtlı olsun; dövizli teklif hazırlansın, PDF olarak verilsin, revize edilsin ve seçilen satırlar siparişe çevrilsin.

2027-01-01 sahip kararı: "CRM modülü ve masaüstü uygulaması dışındaki yapılacak modülleri şimdilik iptal ediyoruz."

Kaynaklar: onaylı plan `docs/plan/envanter-mvp-plani.md`, terimler `GLOSSARY.md`, kararlar `docs/adr/0029` - `0033`. Sahip soruları: `sorular.md`.

## Durum

Bütün parçalar (01-13) yapıldı, incelendi ve denendi (2027-01-01). Açık kalan tek madde: PDF'in Linux'ta denenmesi (issue 06, canlıya geçişte). Denenmeyenler ve bilinen sınırlar issue 12'dedir.

## Kapsam

- Firma Kartı: İlgili Kişiler, Aktiviteler, Teklifler.
- Aday müşteri.
- Teklif: satır başına döviz, liste fiyatı, iskonto, net fiyat, KDV, alternatif kalem, serbest metin satırı; bilgi kuru.
- Müşteriye özel iskonto (genel yüzde, marka ve kategori istisnası).
- Gönderme, revizyon, kapatma, geçmiş.
- Sunucuda üretilen PDF ve Teklif Ayarları.
- Siparişe çevirme; teklif listesi, Excel ve ana sayfa.
- Teslim edilen satışa kuru sonradan elle girme (Kur gir, "Kur yok").
- Yöneticinin girdiği Genel Kur ve kur yazılan yerlerde önerisi.
- Firma Bilgileri ve logo.

## Kapsam dışı

- Tarihli görev ve hatırlatma.
- Programdan e-posta gönderme.
- Teklifte stok ayırma.
- TCMB'den kur alma, para birimlerini çevirip toplama.
- Stok kartında KDV alanı.
- Masaüstü uygulaması (ayrı iştir; CRM ekranları onun da kullanacağı `Otomasyon.Web.Ui` içindedir).

## Sahip kararları (2027-01-01)

Ayrıntı: `sorular.md`.

- S38: kaydı olmayan firmaya teklif, aday müşteri açılarak.
- S39: satır kartsız serbest metin olabilir; siparişe giderken karta bağlanır.
- S40: para birimi satır başına farklı olabilir.
- S41: bağlayıcı kur fatura gününün kurudur; şimdilik elle yazılır.
- S42: fiyatlar KDV hariç.
- S43: liste fiyatı, iskonto ve net fiyat ayrı; PDF'te iskonto teklif başına seçilir.
- S44: gönderilen teklif kilitlenir; değişiklik yeni revizyondur.
- S45: seçilen satır ve miktarlar sipariş olur, kalan açık kalır.
- S46: teklif stok ayırmaz.
- S47: kayıp nedeni isteğe bağlı.
- S72: müşteriye özel iskonto; genel yüzde, marka ya da kategori istisnası, en özeli geçerli.
- Genel kuru yönetici girer; önerilir, elle değiştirilebilir.
- S75: teklif PDF'inde müşterinin adresi yazar.
- S76: firma adı ayarlardan değişir, her yerde aynı görünür.
- S78: logo sonradan değiştirilebilir.

## İş maddeleri

| No | İş | Bağımlı olduğu |
|---|---|---|
| 01 | İlgili kişiler ve aktiviteler (firma kartı) | yok |
| 02 | Aday müşteri | 01 |
| 03 | Teklif sunucusu ve toplamlar | 01, 02 |
| 04 | Teklif ekranları | 03 |
| 05 | Gönderme, revizyon, kapatma | 04 |
| 06 | PDF ve Teklif Ayarları | 05, 13 |
| 07 | Siparişe çevirme | 02, 05 |
| 08 | Liste, Excel ve ana sayfa | 07 |
| 09 | Kuru sonradan girme | yok |
| 10 | Genel kur ve kur önerisi | 09 |
| 11 | Teklifte müşteriye özel iskonto | 04 |
| 13 | Firma bilgileri ve logo | 10 |
| 12 | Son denetim | 01–11, 13 |

09 yalnız Inventory'dedir ve öbürlerinden bağımsız yürür.

## Her işte ortak (ayrıca tekrar edilmez)

- Modüller birbirine yalnız `*.Contracts` ile bağlanır; yeni modülün mimari ve koruma testleri doldurulur.
- Arayüz Türkçe, kod İngilizce; `Otomasyon.Web.Ui` içinde yalnız tarayıcıya özgü çağrı yapılmaz.
- İzinler kanal denetimlidir; telefonda 375 px kullanım.
- İş ve para kuralları önce testle yazılır. Testler geliştirme veritabanına dokunmaz.

## Bitti sayılır

- Aday açma → teklif → gönderme → PDF → revizyon → siparişe çevirme akışı telefonda ve bilgisayarda uçtan uca yürür.
- Ekran, sunucu ve PDF aynı toplamları gösterir.
- Mimari, birim ve LocalDB entegrasyon testlerinin hepsi yeşildir.
