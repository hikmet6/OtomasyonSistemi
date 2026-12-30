# Raf sayımı kördür ve rafı onaya kadar kilitler; fark, sayımın kendi belgesiyle aynı transaction'da düzeltme hareketine dönüşüp kilidi kaldırır

Issue 12 raf bazlı döngüsel sayımı kurar. Bir sayım bir raftır (`inventory.CountSessions`, kod `SAY-000001`, veritabanı dizisi `CountCodes`). Sayım kimliği işlem anahtarından türetilir: SHA-256(`"count:" + firma + ":" + anahtar`) değerinin ilk 16 baytı. Durumlar: Sayılıyor → Onay bekliyor → Onaylandı / İptal.

- **Kilit ve başlık tek işlemdedir.** Başlatma aynı transaction'da iki iş yapar: `UPDATE Bins SET CountLockId = @id WHERE CountLockId IS NULL AND IsActive = 1` ve sayım başlığının eklenmesi. Süzgeçli benzersiz indeks `IX_CountSessions_OpenBin` (`BinId WHERE Status IN (1, 2)`) bir rafta ikinci açık sayımı engeller. Eşzamanlı 16 başlatmadan biri kazanır, öbürleri 409 alır ve "Bu raf SAY-… sayımında." iletisini görür.
- **Kilit girişi de durdurur (S1 = a).** Bu bir ayardır, kod sabiti değil: `Inventory:CountLock:BlocksEntry`, varsayılanı `true`. Kilitli raftan çıkış her zaman reddedilir. Ayar açıkken kilitli rafa giriş de reddedilir. Akıllı seçim kilitli rafı atlar. Kilit, onaya ya da iptale kadar sürer; Onay bekliyor durumunda da kalkmaz. Kilitli raf pasife alınamaz ve silinemez.
- **Kör sayım: satır ile sonuç ayrı tablolardır.** `CountLines`, sayanın çalışma kâğıdıdır. Satır kimliğini istemci üretir, böylece aynı satır iki kez gönderilse de bir kez yazılır. Sayan satırları düzenler ve siler. `CountResults` (sistem, sayılan) onayda ya da kendiliğinden kapanışta yazılır, yalnız eklenir ve sayan onu hiç okumaz. Sayanın okuduğu hiçbir yanıt sistem miktarını, farkı ya da "fark var" bilgisini taşımaz; bunu bir yansıma testi sınar. Tek istisna bitirme yanıtıdır: yalnız Onaylandı mı yoksa Onay bekliyor mu olduğunu söyler.
- **Fark = sayılan − sistem.** Anahtar ürün ile muhafaza durumudur; sayılmayan ürün 0 sayılır. Sistem miktarı, rafta o anahtarla duran belgesiz bakiyelerin toplamıdır. Fark yoksa sayım bitirildiği anda Onaylandı olur ve kilit kalkar.
- **Onay damgayla yeniden doğrulanır.** İnceleme ekranı bir damga taşır: sistem ve sayılan toplamlarının SHA-256 özeti. Onay damgayı sunucuda yeniden hesaplar; tutmazsa 409 döner ("Rafın stoğu ya da sayım siz bakarken değişti").
- **Onay tek transaction'dır.** Bütün fark satırları tek bir `CountAdjustment` isteğiyle, `DocumentRef(CountSession, id)` altında yazılır. Eksik, partilere akıllı seçim sırasıyla düşer. Fazla yeni bir parti açar: tedarikçisiz, bugünün tarihli, kaynak belgesi sayım. Motorun işlem içi kancası (`PostingDocumentHeader.WriteAsync`) hareketle aynı transaction'da sırayla şunları yapar:
  1. Sayımı koşullu olarak Onay bekliyor'dan Onaylandı'ya çevirir.
  2. Hareketten sonra rafın sayılanı tuttuğunu denetler.
  3. Sonuç satırlarını yazar.
  4. Kilidi kaldırır.

  Motor ya da kanca reddederse hiçbir şey yazılmaz; sayım Onay bekliyor kalır, raf kilitli kalır.
- **Kendi sayımının farkı kilitten geçer.** İstisna `CountLockPolicy.Check`'tedir ve yalnız hareket başlığındaki `CountSession` kimliği rafın kilidine eşitse geçer. Belgeyle gelen sayım fazlası pasif kartta da yazılır. 11'in belgesiz Düzeltme girişi ise pasif kartta reddedilmeye devam eder.
- **Kilit sırası: önce raf, sonra sayım satırı.** Bitirme ve iptal rafı XLOCK ile, ardından sayımı koşullu UPDATE ile tutar. Satır ekleme yalnız sayımı tutar. Onayda motor rafı S kilidiyle tutar, kanca önce sayımı X ile alır, sonra rafı X'e yükseltir. Aynı rafta iki onayın yarattığı kilitlenmeyi motorun deadlock yeniden denemesi çözer. Yarışı kaybeden onay sayımın yeni durumundan yanıtlanır:
  - aynı anahtarla gönderilmişse ilk onayın yanıtı,
  - başka anahtarla gönderilmişse "başka bir onayla onaylandı",
  - sayım yeniden saymaya gönderilmişse "Sayım yeniden saymaya gönderildi.",
  - sayım iptal edilmişse "Sayım iptal edildi.".

  Onaylayan anahtar sayımda saklanır (`CountSessions.ApprovalKey`). Hareket yazmayan onay da (fark onaydan önce kendiliğinden kapanmışsa) aynı anahtarla tekrarlandığında ilk yanıtı alır. Kaybeden iptal de sayımın yeni durumunu söyler.
- **Takip edilen kartın satırı muhafaza durumu taşır.** Kategorisi muhafaza durumunu takip eden kartın sayım satırı durumsuz kabul edilmez ("Muhafaza durumunu seçin."). Satır değiştirilirken durum gönderilmezse kayıtlı durum korunur. Onayda bir fazlanın sayıldığı durum artık mal almıyorsa (durum pasif ya da kategori takibi kapatılmış) onay 409 ile reddedilir. İleti sayımı "Yeniden say" ile geri göndermeyi söyler; sayan satırın durumunu düzeltir.
- **Ters kayıt kaynağını adlandırır.** Hareketin tersi kendi raflarını açıkça adlandırır (`SourceNamed`). Kilitli raftan çıkan ya da kilitli rafa giren ters kayıt bu yüzden beklemeden kilit iletisiyle reddedilir.
- **Yeniden say ve iptal.** Yeniden say yalnız Onay bekliyor'daki sayıma uygulanır; not zorunludur ve sayana gösterilir. Satırlar ve kilit kalır. Sayılıyor'daki sayımı sayan ya da onaylayan iptal eder, Onay bekleyeni yalnız onaylayan. İptalde stok değişmez, kilit kalkar, satırlar kayıtta kalır.

## Considered Options

- **Kilidi bitirmede kaldırıp farkı sonra yazmak.** Reddedildi. Fark yazılana kadar raf hareket eder ve delta yanlış çıkar; bunu önlemek için anlık görüntü tutmak gerekirdi. Kilit, fark yazılırken kalkar.
- **Önce kilidi kaldır, sonra düzeltmeyi yaz (iki adım).** Reddedildi. Arada stok değişebilir; yarıda kalırsa fark kaybolur. Yerine "kendi sayımının farkı geçer" istisnası ve işlem içi kanca seçildi.
- **Sayım fazlasını rafın mevcut partisine yazmak.** Reddedildi. Tedarikçi izini tahmine bağlardı (10-S3: sayım fazlasında tedarikçi yoktur).
- **Sayım sırasında girişi serbest bırakmak (S1 = b).** Varsayılan olarak reddedildi: sayım sırasında rafa giren mal yanlışlıkla fazla görünürdü. Ayar yine de kapatılabilir (`appsettings.json`, ortamda `Inventory__CountLock__BlocksEntry`). Kapalıyken inceleme ekranı sayım başladıktan sonra rafa gireni listeler (`EntriesSinceStart`); Raf Sorgula ve raf kutusu da yalnız çıkışın kilitli olduğunu söyler. Damga bugünkü stoğu kapsadığı için giriş onayı 409'a çevirir. Onayın hareket sonrası raf denetimi de yanlış yazmayı ayrıca önler.
- **Sayanın satırı ile sonucu tek tabloda tutmak (plan: `CountSession (+Line)`).** Reddedildi. Sayan ya sistem miktarını okurdu ya da kör olmayan bir tabloyu düzenlerdi.
- **Onay anahtarını sayımdan türetmek (`"count-approve:" + id`).** Reddedildi. İstemcinin anahtarı kullanılır; onayın tekliğini kancanın koşullu durum değişimi sağlar.

## Consequences

- Onaylanmamış fark stoğu hiçbir zaman değiştirmez. Onay bekleyen sayım rafı kilitli tutar. Bu yüzden özet (`GET /api/counts/summary`: açık, onay bekleyen, 24 saati geçen) 16'nın Bekleyen İşler'ine bağlanır. Kendiliğinden iptal yoktur.
- Raf Sorgula ve Stok Durumu kör değildir. `Stock.View` izni olan kullanıcı sayım sürerken de rafın miktarını görür; körlük sayım ekranının kuralıdır.
- Sayanın ürün araması stok göstermez (`ProductPicker` şubesiz). Arama yanıtı yine de şube başına kullanılabilir stoğu taşır; `Stock.View` izni olan sayan bunu tarayıcı araçlarında görebilir. Bu, Raf Sorgula gibi bilinen bir sınırdır.
- Sayım Farkları raporu (`GET /api/counts/differences`) `CountResults`'tan okunur. Hareketin ters çevrilmesi sonucu değiştirmez: sonuç, onay anının kaydıdır.
- Rezervasyon iptalinde önerilen dönüş rafı kilitli rafı atlar; mal Gelenler'e döner.
- **T2:** Dönemsel tam sayım (çok raflı oturum) ile Gelenler ve Hasarlı sayımı aynı `CountSession` başlığını genişletir. Sayım Görevi genişletmez: kendi tablosu vardır ve onaylanan sayım onu kapatır (ADR 0019). `DocumentKind` sayıları saklıdır.

## T2-10 ile değişenler (ADR 0023)

Raf sayımı değişmez. Gelenler ve Hasarlı da aynı sayımla sayılır ve şunlar onlar için farklıdır:

- **Kilit yalnız sayılırken sürer;** bitirilince, onay beklerken de kalkar.
- **`CountResults` bitirmede yazılır** ve onay bu farkı bugünkü stoğa yazar; "hareketten sonra raf sayılanı tutuyor mu" denetimi yerine başka retler vardır. "Yeniden say" ve iptal sonucu siler; "yalnız eklenir" alanlar için geçerli değildir. "Yeniden say" satırları da siler.
- "Kilidi bitirmede kaldırıp farkı sonra yazmak" reddi alanlar için geçerli değildir: görüntü `CountResults`'ta saklanır.
- Hasarlı'da sistem miktarına karar bekleyen (mal kabule bağlı) mal da girer.
- Tam sayım `CountSession` başlığını genişletmez; ayrı bir kayıttır.
