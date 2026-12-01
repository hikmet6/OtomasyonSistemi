# Eşdeğerlik elle grup yerine ana kod + belirleyici ek sınıflarından hesaplanır

İlk turda eşdeğer ürünleri elle gruplamaya karar vermiştik. 50.000 stok kartında bu sürdürülemez; kullanıcının eşdeğerlik tablosu da kuralı açıkça koyuyor: ana kod aynı ve belirleyici eklerin anlamı aynıysa ürünler eşdeğerdir (`SKF 6204-2RSH` = `NSK 6204DDU` = `ORS 6204 2RS`). Bu yüzden rulman, lineer rulman ve kayışta eşdeğerliği sistem hesaplar: tam kod normalize edilir, kategoriye göre ana kod ve eklere ayrıştırılır, ana kod eş/kural tablosundan kanonik hale getirilir ve kanonik ana kod ile sıralı belirleyici sınıflar bir eşdeğerlik anahtarı oluşturur. Ek Kod Sözlüğü, sınıf ilişkileri, ana kod eşleri, kart istisnaları ve eşdeğer grupları yöneticinin ekrandan düzenlediği tablolardır; bir değişiklik etkilenen kartların anahtarlarını yeniden hesaplatır.

## Considered Options

- **Elle eşdeğer grupları (her yerde):** Ek kodu olan ürünlerde binlerce grubu elle tutmak gerekir ve yeni kart açıldıkça bozulur; yalnızca ek mantığı olmayan ürünler (gres, kaplin…) için korundu.
- **Tam metin / benzerlik araması:** `6204 ZZ C3` ile `6204 ZZ`'yi benzer bulur ama eşdeğer değildir; kuralı ifade edemez, reddedildi.

## Consequences

- Sözlükte karşılığı olmayan ek, kartı "eşdeğerliği belirsiz" bırakır ve Tanımsız Ekler kuyruğuna düşer; bu kuyruk boşaltılmadan arama eksik kalır.
- Aynı harf ürün grubuna, konuma ve markaya göre farklı anlam taşır (B: kayışta profil, eğik bilyalıda 40°); sözlük kaydı bu yüzden bir kategori düğümüne bağlıdır ve daha özel kategori geneli ezer.
- Arama sonuçları katmanlıdır: tam eşdeğer → koşullu eşdeğer → aynı ana kodda yazılan ekleri içeren varyantlar → aynı ana koddaki diğer varyantlar → aynı ebattaki diğer ana kodlar. Son yazılan parça tamamlanmamış sayılır.
