# Alım Önerisi okuma anında, bütün lokasyonlar için ve tek anın stokundan hesaplanır

Durum: kabul edildi (2026-12-30).

T2 issue 12. Eşdeğerlik kümesi ve temel birim başına bir satır vardır (küme kuralı ADR 0024). Saklanan öneri yoktur; yalnız kategorinin **Hedef ay**'ı saklanır. Para yoktur.

## Formül

**Öneri = aylık ortalama satış (90 gün) × hedef ay + bekleyen sipariş − eldeki.** Sıfırın altına inmez; tam sayılı birimde yukarı tam sayıya, ötekilerde üç ondalığa yuvarlanır.

- Ay 30 gündür. Satış `Sale` + `Deliver`'dır (ADR 0024), bütün lokasyonlardan. Ekran 30, 90 ve 365 günü gösterir; öneri 90 günü kullanır.
- **Bekleyen sipariş** formüldedir: tahsis, **Bağlı transfer**, belge alanındaki mal ve teslim bunu karşılamamıştır. Müşteri bu malı bekliyor ve eldeki onu içermiyor.
- **Veri günü:** ilk geçerli satıştan bugüne (ikisi de sayılır), en çok dönemin uzunluğu; hiç satış yoksa 0. Bölen en az 30'dur; yoksa bu hafta bir kez satılan kart hızlı görünürdü. Ekran veri gününü yazar.
- Hesap yuvarlanmış aylık rakamdan değil, kesin değerden yapılır ve bir kez bölünür.

## Eldeki

Bütün lokasyonların toplamıdır. **İkmal Önerisi**'nin **Eldeki**'sinden farklıdır.

| Mal | Sayılır mı |
|---|---|
| Raf ve **Gelenler** | evet |
| **Tahsis** | düşülür; bir lokasyonda oradaki maldan fazlası düşülmez |
| Bağsız transferin toplanmış ya da yoldaki malı; karar bekleyen eksik | evet |
| **Rafa geri alınacak** | evet |
| **Kontrolde** (bekleyen mal kabul) | evet |
| Siparişin ya da ayırmanın hâlâ istediği mal | hayır |
| **Hasarlı** (tutulan mal dahil) | hayır |

Müşteriye gidecek mal işletmenin satacağı mal değildir; hasarlı mal satılamaz.

**Bağlı ve bağsız**, sipariş ve ürün başına, o siparişin bütün bağlı transferleri birlikte:

- İhtiyaç: istenen − teslim edilen − belge alanındaki (sıfırın altına inmez; iptal ya da kapalı siparişte 0).
- Önce ayrılmış olan düşülür: siparişin kendi tahsisi ve bağlı transferin toplanmamış miktarı.
- İhtiyacın kalanı kadar hareket eden mal müşterinindir ve sayılmaz; önce yoldakinden, sonra **Gidecekler**'dekinden alınır. Fazlası sayılır.
- Tahsis edilmiş miktar ihtiyacı aşıyorsa (mal başka yoldan gelmiş) aşan kısım boştadır: **Tahsisli** o kadar azaltılır, `max(0, sipariş tahsisi + toplanmamış − ihtiyaç)`. Bu yüzden bu ekranın Tahsisli'si Stok Durumu'nunkinden düşük olabilir.

## Hedef ay

- Kategoride boş bırakılabilir. Boşsa en yakın üst kategoriden, hiçbirinde yoksa 3.
- Tam sayı, 0-120. **0 stok tutulmaz** demektir: yalnız bekleyen sipariş önerilir.
- Satırın (küme + birim) aktif kartları farklı kategorilerdeyse **en büyüğü** alınır: kart sırasına bağlı değildir ve malı bulundurma yönünde yanılır.

## Kartlar

- Pasif kartların satışı ve stoku kümeye katılır. Aktif kartı olmayan küme ve birim listelenmez.
- Satırda rakamı olan kartlar durur. Bunların hiçbiri aktif değilse aktif kartlar da 0 rakamlarıyla listelenir ve aranabilir: alınacak kart onlardan biridir.
- Metin (en az 2 karakter) ve kategori süzgeci küme seçer, rakam değiştirmez.

## İki modül, tek an

Satış, kart ve bekleyen mal kabul Reporting'de, stok ve sipariş rakamları Inventory'de okunur. Reporting tek SNAPSHOT işlemi açar ve `DbTransaction`'ını `IPurchaseStock`'a (`Inventory.Contracts`) verir. Inventory o bağlantıda kendi context'ini kurar; scoped context'i kullanmaz, çünkü o başka bağlantıdır. Lokasyon listesi ve grup adları işlemin dışında okunur.

Bağlı/bağsız kuralı view'e yazılmadı: sipariş kuralları (`OrderRules`, `OrderGoods`, `OrderPutBack`, `OrderWaiting`) Inventory'dedir ve SQL'de ikinci kopyası sipariş ekranlarından ayrılabilirdi.

## İzin

`Inventory.PurchaseSuggestion.View` ve `.Export`; başlangıçta Şube Sorumlusu ve Yönetici. Rakamlar **kullanıcının lokasyon sınırına bakmaz** (alım bütün işletme için yapılır); bu yüzden hareket ya da stok görme izni yetmez.

## Considered Options

- **Öneriyi saklamak ya da geceleri hesaplamak.** Reddedildi. Okuma anında güncel ve ölçüm yeterli.
- **Stok rakamlarını `reporting` view'lerinden almak.** Reddedildi. Yukarıdaki kurallar kopyalanırdı.
- **İki ayrı okuma.** Reddedildi. Arada yazılan bir satış ya da transfer malı iki kez sayar ya da düşürür.
- **Var olan hareket ya da stok iznini kullanmak.** Reddedildi. Onlar lokasyonla sınırlıdır.
- **Lokasyon min/maks'ını formüle katmak.** Reddedildi. O **İkmal Önerisi**'nin işidir.
- **İndeks eklemek.** Eklenmedi. Ölçüm bütçe içinde.

## Consequences

- **Kalıcı biçimler:** Excel anahtarı `alim-onerisi`; ekran yolu `/alim-onerisi`, ekran anahtarı `alim-onerisi`; API `/api/reports/purchase-suggestion`; izin anahtarları `Inventory.PurchaseSuggestion.View` ve `.Export`.
- **Göçler:** Catalog `MakeCategoryTargetMonthsOptional` (sütun boş olabilir; yazılmış 3'ler boşaltılır, `Down` boşları 3 yapar) ve Reporting `AddPurchaseSuggestionViews` (`reporting.Cards`, `reporting.Categories`). Inventory göçü yoktur.

Kabul edilen sınırlar:

- Tedarikçiye sipariş verilip henüz gelmemiş mal sistemde yoktur; **Mal Kabul** açılana kadar aynı mal yeniden önerilir.
- **Kontrolde** sayılan hasarlıyı ve fazlayı da içerir; kontrol bitene kadar öneri düşük kalabilir.
- Lokasyon min/maks formülde yoktur; bir lokasyon min altındayken öneri 0 olabilir.
- Mevsim ve eğilim yoktur. Stoksuz geçen süre ortalamayı düşürür; tek seferlik büyük satış da sayılır.
- Satış geçmişi canlıya geçişten başlar (S24).
- Excel'de 50.001 tek kartlı grup (100.002 satır) reddedilir ("Çok fazla satır; filtreyi daraltın.").
- Ekran listesi 50.001 kartta yaklaşık 1,6 s sürer (bütçe 2 s); ölçümde sipariş ve transfer yoktu. Ayrı bir ölçümde 2.600 sipariş yaklaşık 0,37 s ekledi; ikisi birlikte ölçülmedi.
