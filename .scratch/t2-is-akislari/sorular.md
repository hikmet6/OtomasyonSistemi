# T2 – Sahip soruları

Durum: kararlar alındı (2026-12-22)

**[geri dönüşsüz/veri biçimi]** işaretli sorular sahibe sorulur. **[sonradan değişebilir]** olanlarda denetleyici öneriyle ilerleyebilir; sonradan ayardan ya da küçük bir değişiklikle döner.

## 01 – Mal kabul

### S1. Giriş Tarihi hangi gün olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Mal bir gün gelip ertesi gün kontrol edilebilir. "Önce giren önce çıkar" bu tarihe göre çalışır ve tarih sonradan değiştirilemez.

Seçenekler: a) Malın geldiği gün. b) Kontrolün bittiği gün.

Önerim: a.

**Karar (2026-12-22):** sahip: a — Giriş Tarihi malın geldiği gündür.

### S2. Alış fiyatı mal kabulden sonra, faturayla gelirse ne olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan: alış fiyatı isteğe bağlı. Bugünkü kural: stoğa giren malın giriş bilgileri (fiyat dahil) sonradan değiştirilemez.

Seçenekler: a) Fiyat yalnız kontrol bitirilirken girilir, sonra girilemez. b) Sonradan "fiyat ekle" olsun: boş fiyat bir kez doldurulur, kimin ne zaman yazdığı tutulur.

Önerim: b (fatura çoğu zaman maldan sonra gelir; yoksa maliyet hep boş kalır).

**Karar (2026-12-22):** sahip: b — boş alış fiyatı sonradan bir kez doldurulabilir; kimin ne zaman yazdığı tutulur. Ek karar: Yönetici alış fiyatını her zaman değiştirebilir; her değişiklikte kim, ne zaman ve eski değer tutulur.

### S3. Tedarikçiye iade edilecek mal stoktan ne zaman düşsün? **[sonradan değişebilir]**

Bağlam: Plan: sorumlu uyuşmazlığı onaylar ya da tedarikçiye iade eder.

Seçenekler: a) Mal Hasarlı (ya da Gelenler) alanında bekler; tedarikçiye verildiği gün "iade edildi" denir ve stoktan düşer. b) İade kararı verildiği anda düşer.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — mal Hasarlı/Gelenler'de bekler, tedarikçiye verildiği gün stoktan düşer.

### S4. Mal kabul açmadan hızlı "Alış girişi" kalsın mı? **[sonradan değişebilir]**

Bağlam: Bugün Stok Giriş ekranından doğrudan alış girilebiliyor.

Seçenekler: a) Kalsın, yalnız yetkili kullansın. b) Kaldırılsın; her alış mal kabulden geçsin.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — hızlı "Alış girişi" kalır, yalnız yetkili kullanır.

### S5. Sayan kişi belgedeki miktarı görsün mü? **[sonradan değişebilir]**

Bağlam: Plan satırda belgedeki ve sayılan miktarı birlikte ister.

Seçenekler: a) Görsün. b) Görmeden saysın, fark sonra çıksın.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — sayan kişi belgedeki miktarı görür.

## 02 – Raflama

### S6. Malın bir kısmı raflanıp kalanı bekleyebilsin mi? **[sonradan değişebilir]**

Bağlam: Plan: çalışan rafı ve miktarı değiştirebilir.

Seçenekler: a) Evet, kalan Gelenler'de listede açık durur. b) Liste ancak tamamı raflanınca kaydedilir.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — kısmi raflama olur, kalan Gelenler'de listede açık durur.

## 03 – Sipariş

### S7. Ayırma ile Sipariş tek belge, tek numara mı olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan ve sözlük: tek "Müşteri Siparişi", iki türü var. Bugün yalnız Ayırma var ve AYR-000001 diye numaralanıyor.

Seçenekler: a) Tek belge: ayırma siparişe dönünce aynı numarayla devam eder. b) Ayrı belge: siparişe dönünce yeni numara açılır, ayırma kapanır.

Önerim: a; yeni belgelerin hepsi tek seri (ör. MS-000001), eski AYR- numaraları olduğu gibi kalır.

**Karar (2026-12-22):** sahip: a — tek belge, tek yeni seri (ör. MS-000001); eski AYR- numaraları olduğu gibi kalır.

### S8. Elde olmayan ürün için sipariş alınabilsin mi? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan: sipariş → tahsis (eldeki maldan yazma). Satın alma sonraki fazda; "gelecek mal" bilgisi henüz yok.

Seçenekler: a) Hayır, yalnız eldeki satılabilir mal kadar. b) Evet, eksik kalan "bekleyen" olarak siparişte durur, mal gelince uyarılır.

Önerim: "gelince ayırırız" diye sık sipariş alıyorsanız b, yoksa a.

**Karar (2026-12-22):** sahip: b — evet; eksik kalan miktar siparişte "bekleyen" olarak durur, mal gelince uyarılır.

### S9. Başka siparişe tahsisli malı kim satabilsin? **[sonradan değişebilir]**

Bağlam: Plan: ayrı bir "tahsisi aşma" izni var.

Seçenekler: a) Yalnız Şube Sorumlusu ve Yönetici. b) Satış Personeli de.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — yalnız Şube Sorumlusu ve Yönetici.

### S10. Siparişin de son günü olsun mu? **[sonradan değişebilir]**

Bağlam: Ayırmanın varsayılan süresi 7 gün; sipariş için planda süre yok.

Seçenekler: a) Yok, yalnız öncelik (Normal/Acil). b) İsteğe bağlı teslim tarihi; geçince uyarı.

Önerim: b.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: b — isteğe bağlı teslim tarihi; geçince uyarı.

## 04 – Toplama ve teslim

### S11. Teslimin kendi numaralı fişi ve "teslim alan" bilgisi olsun mu? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan kısmi teslim ister; sonraki fazda bir fatura birden çok teslimi kapsayacak. Geçmiş teslimlere sonradan bilgi eklenemez.

Seçenekler: a) Her teslim numaralı bir fiş olur; teslim alanın adı isteğe bağlı yazılır. b) Yalnız siparişin hareketi olarak kalır.

Önerim: a.

**Karar (2026-12-22):** sahip: a — her teslim numaralı bir fiş olur; "teslim alan" isteğe bağlıdır.

### S12. Raftan alınıp tezgahta hemen verilen satış toplama listesi istesin mi? **[sonradan değişebilir]**

Bağlam: Plan "toplama listeleri tüm çıkışlar için" diyor; bugün Stok Çıkış doğrudan satıyor.

Seçenekler: a) Hayır, bugünkü gibi doğrudan. b) Her satış önce liste açsın.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — tezgah satışı toplama listesi istemez.

### S13. Sipariş toplanmadan doğrudan teslim edilebilsin mi? **[sonradan değişebilir]**

Bağlam: Plan bunu ayırma için söylüyor.

Seçenekler: a) Evet, tezgahta tek adım (raf seçilerek). b) Hayır, önce toplanır.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — tezgahta raf seçilerek tek adımda teslim edilebilir.

### S28. Siparişsiz tezgah satışında da numaralı teslim fişi kesilsin mi? **[geri dönüşsüz/veri biçimi]**

Bağlam: S11 sipariş ve ayırma teslimlerini söylüyor; tezgahtan doğrudan "Sat" sipariş değildir. İleride bir fatura birkaç fişi kapsayacak; geçmiş satışa sonradan fiş verilemez.

Seçenekler: a) Hayır, fiş yalnız sipariş ve ayırma teslimlerinde. b) Evet, her tezgah satışına da fiş numarası verilsin.

Önerim: a; veresiye verip sonradan toplu fatura kestiğiniz tezgah satışları çoksa b.

**Karar (2026-12-27):** sahip: b — her tezgah satışı da numaralı teslim fişi alır.

### S29. Teslim ederken fiyat yazılmazsa, siparişte konuşulan fiyat satışa yazılsın mı? **[geri dönüşsüz/veri biçimi]**

Bağlam: Satışa yazılan fiyat stok defterinde değiştirilemez. Fiyat görme yetkisi olmayan çalışan teslim ettiğinde satış fiyatsız kalıyor.

Seçenekler: a) Evet, siparişteki fiyat kendiliğinden yazılır. b) Hayır, yalnız teslimde elle yazılan yazılır.

Önerim: a.

**Karar (2026-12-27):** sahip: teslim ederken fiyat olmaz; fiyat sipariş ya da satış sırasında olur; yetkisi olan fiyatı değiştirir. Uygulaması: teslim ekranında fiyat alanı yoktur, belgedeki fiyat satışa yazılır; yetkili açık belgede ve yazılmış satışta fiyatı değiştirir (yazılmış satışta izli düzeltme kaydı; defter değişmez).

## 05 – Bulunamadı

### S14. "Bulunamadı" denince o raf kilitlensin mi? **[sonradan değişebilir]**

Bağlam: Plan: raf için sayım görevi açılır, raf önerilerde sona düşer.

Seçenekler: a) Hayır, stok sayıma kadar aynı kalır. b) Raf sayılana kadar çıkış kilitlenir.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — raf kilitlenmez, stok sayıma kadar aynı kalır.

## 06 – Transfer

### S15. Yoldaki mal hangi lokasyonun sayılsın? **[geri dönüşsüz/veri biçimi]**

Bağlam: Mal depodan çıktı, mağazada henüz teslim alınmadı. Bu, raporları ve kimin göreceğini etkiler; geçmiş kayıtların biçimini de belirler.

Seçenekler: a) Gönderenin (teslim alınana kadar). b) Alanın (araca yüklendiği andan itibaren).

Önerim: a; belgeyi iki taraf da görür.

**Karar (2026-12-22):** sahip: a — mal teslim alınana kadar gönderenindir; belgeyi iki taraf da görür.

### S16. Teslim alırken eksik çıkan mal nereye yazılsın? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan yalnız "uyuşmazlık açılır" diyor.

Seçenekler: a) Yolda görünmeye devam eder; sorumlu karar verir: bulundu, gönderende kalmış (rafa döner) ya da kayıp (stoktan düşer). b) Teslim alırken hemen kayıp sayılır.

Önerim: a.

**Karar (2026-12-22):** sahip: a — eksik mal yolda görünmeye devam eder; sorumlu karar verir (bulundu / gönderende kalmış / kayıp).

### S17. Toplanan transfer malı araç kalkana kadar Gidecekler'de beklesin mi? **[sonradan değişebilir]**

Bağlam: Alan tanımı giden transferi de sayıyor; akış anlatımı toplamadan doğrudan Yoldaki'ye geçiyor.

Seçenekler: a) Gidecekler'e girer, "Araç çıktı" ile yola geçer. b) Toplanınca hemen yolda sayılır.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — mal Gidecekler'de bekler, "Araç çıktı" ile yola geçer.

### S30. Teslim alırken gönderilenden fazla ya da listede olmayan mal çıkarsa ne olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Mal deftere göre hâlâ gönderenin rafındadır; alanın stoğuna girmesi gönderenin stoğunu düşürür.

Seçenekler: a) Alan kişi "fazla mal" diye yazar; gönderen lokasyonun sorumlusu onaylarsa transfere eklenir ve teslim alınır, reddederse gerekçe yazar. Onaya kadar alanın stoğunda görünmez. b) Alan kişi doğrudan teslim alır; gönderenin stoğundan kendiliğinden düşer.

Önerim: a.

**Karar (2026-12-28):** sahip: a — fazla mal bildirilir, gönderenin sorumlusu onaylar ya da gerekçeyle reddeder.

### S31. Sevk fişi nasıl numaralansın? **[geri dönüşsüz/veri biçimi]**

Bağlam: Fazla mal sonradan eklenince aynı transferin ikinci bir fişi olabilir.

Seçenekler: a) Her "Araç çıktı" kendi numarasını alır (`SF-000001`); transfer `TR-000001` ile kalır. b) Fişte yalnız transfer numarası yazar.

Önerim: a.

**Karar (2026-12-28):** sahip: a — her "Araç çıktı" kendi `SF-` numarasını alır.

## 07 – İkmal

### S18. İkmal önerisi mağazayı hangi seviyeye tamamlasın? **[sonradan değişebilir]**

Bağlam: Plan: min altındaki ürünler önerilir.

Seçenekler: a) Maks seviyesine (maks yoksa min). b) Yalnız min seviyesine.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — maks seviyesine tamamlanır (maks yoksa min).

## 08 – Depodan getir

### S19. "Depodan getir" müşteri adı olmadan yapılabilsin mi? **[sonradan değişebilir]**

Bağlam: Satışa bağlı acil sipariş açılır; sipariş normalde müşterilidir. Adsız satış müşteri raporlarında görünmez.

Seçenekler: a) Müşteri zorunlu (tanınmayan için "Perakende" carisi). b) Boş bırakılabilir.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — müşteri zorunlu (tanınmayan için "Perakende" carisi).

### S32. Aynı araçla iki müşterinin malı gidiyorsa sevk kağıdı nasıl olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Siparişe bağlı mal depodan transferle gelir; transferin ve sevk fişinin numarası kalıcıdır.

Seçenekler: a) Her siparişin kendi transfer (`TR-`) ve sevk fişi (`SF-`) numarası olur; araçta iki kağıt gider. b) Tek transfer ve tek fiş; her satırda sipariş numarası yazar.

Önerim: a.

**Karar (2026-12-28):** sahip: a — her siparişin kendi `TR-` ve `SF-` numarası olur.

## 09 – Dağıtım ve rafa geri al

### S20. Dağıtıma çıkan mal ne zaman satılmış sayılsın? **[geri dönüşsüz/veri biçimi]**

Bağlam: Plan: dağıtım listesi yazdırılır, araç/şoför kaydı yok. Satış tarihi sonradan değiştirilemez.

Seçenekler: a) Araç çıkarken (listedekiler teslim edilmiş yazılır; dönen olursa geri alınır). b) Araç dönünce "teslim edildi" işaretlenince (o ana kadar Gidecekler'de).

Önerim: b.

**Karar (2026-12-22):** sahip: b — satış, araç dönüp "teslim edildi" işaretlenince yazılır; o ana kadar mal Gidecekler'de durur.

### S21. Rafa geri alınan malın muhafaza durumu sorulsun mu? **[sonradan değişebilir]**

Bağlam: Mal yolda açılmış olabilir.

Seçenekler: a) Eski durum hazır gelir, değiştirilebilir. b) Sorulmaz.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — eski muhafaza durumu hazır gelir, değiştirilebilir.

### S33. Sipariş iptal edilince ya da azaltılınca, hazırlanmış mal ne zaman rafa dönmüş sayılsın? **[geri dönüşsüz/geçmiş kaydı]**

Bağlam: Bugün iptal anında defterde rafa döner; mal gerçekte hâlâ Gidecekler'dedir. Plan §6 "Rafa Geri Al listesine düşer" der.

Seçenekler: a) "Rafa geri alınacak" listesinde bekler; çalışan rafa koyup onaylayınca raf kaydı yazılır, o ana kadar satılabilir değildir. b) Bugünkü gibi, iptal ya da azaltma anında.

Önerim: a.

**Karar (2026-12-29):** sahip: a — çalışan malı rafa koyup onaylayınca döner.

### S34. Dağıtım listesi nasıl tutulsun? **[geri dönüşsüz/belge numarası]**

Bağlam: Araç ve şoför kaydı yoktur; her müşterinin teslimi zaten numaralı teslim fişiyle kayıtlıdır.

Seçenekler: a) Yalnız yazdırılan kağıt, numarası ve geçmişi yok. b) Numaralı belge; hangi gün hangi siparişlerin araca çıktığı sonradan görülür.

Önerim: a.

**Karar (2026-12-29):** sahip: b — numaralı belge. Sahip ayrıca eski listelerin (ör. 12 ayını dolduranların) belirlediği saatte kendiliğinden silinebilmesini istedi; bu yüzden liste, satışa ve teslim fişine dokunmadan silinebilir kurulur. Silme işi: issue 14.

## 10 – Tam sayım

### S22. Tam sayım sırasında satış dursun mu? **[sonradan değişebilir]**

Bağlam: Plan: sayılan raftan çıkış kilitlenir.

Seçenekler: a) Yalnız o an sayılan raf kilitlenir; raf raf onaylanır, satış sürer. b) Sayım bitene kadar bütün lokasyon kilitlenir.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — yalnız sayılan raf kilitlenir, satış sürer.

### S35. Tam sayımın kendi numarası olsun mu? **[geri dönüşsüz/belge numarası]**

Bağlam: Tam sayım, mağazadaki ya da depodaki bütün rafların bir dönemde sayılmasıdır. Her rafın sayımı zaten ayrı numara alır (SAY-000001).

Seçenekler: a) Numarası olmasın; lokasyon ve başlama tarihiyle anılsın. b) Her tam sayım ayrıca numara alsın (TS-000001).

Önerim: b (öbür bütün belgeler numaralıdır).

**Karar (2026-12-29):** sahip: b — her tam sayım numara alır (`TS-000001`).

### S36. Müşteriye ayrılmış ve gönderilmeyi bekleyen mal sayımda nasıl denetlensin? **[veri biçimi]**

Bağlam: Bu mallar belli bir siparişe ya da transfere bağlıdır; raf gibi sayılıp düzeltilemez. Eksik çıkarsa düzeltme o siparişten yapılır.

Seçenekler: a) Program listeyi gösterir; çalışan gözle bakar; kontrol edildiği kaydedilmez. b) Her belge için "var" ya da "eksik" işaretlenir; kimin ne zaman baktığı sayım kaydında saklanır.

Önerim: a.

**Karar (2026-12-29):** sahip: a — program listeyi gösterir, gözle bakılır, kontrol kaydedilmez.

## 11 – Satış raporları

### S23. Satış raporuna neler girsin? **[sonradan değişebilir]**

Bağlam: Plan: teslim edilen miktar satış sayılır.

Seçenekler: a) Yalnız satış ve teslim. b) İç kullanım da.

Önerim: a (fire ve transfer hiçbir durumda girmez).

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — yalnız satış ve teslim.

## 12 – Alım önerisi

### S24. Eski satışlar (Excel, defter, muhasebe programı) sisteme aktarılsın mı? **[geri dönüşsüz/veri biçimi]**

Bağlam: Canlıya geçiş T2 sonrasında; açılışta sistemde satış geçmişi olmayacak, satış hızı ve alım önerisi aylarca boş ya da yanıltıcı kalır.

Seçenekler: a) Hayır, sıfırdan birikir. b) Evet, ürün × müşteri × tarih × miktar dosyası yalnız rapor ve öneri için alınır (stoğu değiştirmez); dosyanın bir örneği gerekir.

Önerim: elinizde düzenli satış kaydı varsa b, yoksa a.

**Karar (2026-12-22):** sahip: a — hayır; düzenli satış kaydı yok, satış geçmişi sıfırdan birikir.

### S25. Alım önerisi hangi döneme baksın ve markayı nasıl göstersin? **[sonradan değişebilir]**

Bağlam: Plan: aylık ortalama × hedef ay (varsayılan 3) − satılabilir; talep eşdeğer ürünlerde toplanır.

Seçenekler: a) Son 90 gün; toplam ihtiyaç bir kez gösterilir, markalar altında satışlarıyla listelenir. b) Son 365 gün; yalnız en çok satılan marka önerilir.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — son 90 gün; toplam ihtiyaç bir kez, markalar altında satışlarıyla.

## 13 – Bildirimler

### S26. "Okundu" kişiye mi, cihaza mı bağlı olsun? **[geri dönüşsüz/veri biçimi]**

Bağlam: Zil bugün yalnız bekleyen iş sayaçlarını gösteriyor; T2'de bildirimler saklanacak.

Seçenekler: a) Kişiye: telefonda okuduğum bilgisayarda da okunmuş olur. b) Cihaza: her cihazda ayrı.

Önerim: a.

**Karar (2026-12-22):** sahip: a — "okundu" kişiye bağlıdır.

### S27. Hangi olaylar bildirim üretsin? **[sonradan değişebilir]**

Bağlam: Plan: yalnız uygulama içinde (zil).

Seçenekler: a) Yalnız eylem isteyenler: acil sipariş, gelen transfer, mal kabul uyuşmazlığı, onay bekleyen sayım. b) Her belge durum değişikliği.

Önerim: a.

**Karar (2026-12-22):** denetleyici, önerildiği gibi: a — yalnız eylem isteyen olaylar bildirim üretir.

## Çelişkiler (plan, sözlük, T1 kararları, kod)

**Çelişki 1 — "Kontrolde" kolonu.** Plan §5 kontrolü bitmemiş malı ayrı kolonda gösterir; §6'ya göre ise mal stoğa ancak kontrol bitince girer. Öneri: Kolon stok bakiyesinden değil açık mal kabul belgelerinden hesaplanır (01).

**Karar:** öneri kabul edildi.

**Çelişki 2 — "Tedarikte" kolonu.** T1-15 devri Stok Durumu'na T2'de Kontrolde ve Tedarikte eklenir diyor; plana göre Tedarikte satın alma siparişlerinden gelir ve MVP'de yoktur. Öneri: T2 yalnız Kontrolde'yi ekler; Tedarikte Satın Alma fazında.

**Karar:** öneri kabul edildi.

**Çelişki 3 — Toplama listesi "tüm çıkışlar".** Plan §6 böyle diyor; T1'de tezgah satışı, fire ve iç kullanım Stok Çıkış'tan doğrudan yazılıyor. Öneri: Liste sipariş, transfer ve depodan getir için; anlık çıkışlar doğrudan kalır (S12).

**Karar:** öneri kabul edildi.

**Çelişki 4 — Giden transfer ve Gidecekler.** Plan §5 ve sözlük Gidecekler'e giden transferi de koyuyor; §6 akışı "transfer + toplama → Yoldaki". Öneri: Her toplama Gidecekler'den geçer (S17 a).

**Karar:** öneri kabul edildi.

**Çelişki 5 — Ayırma ayrı belge.** Plan ve sözlük tek "Müşteri Siparişi" diyor; kodda Ayırma kendi başlık tablosunda ve satırları hareketlerden okunuyor (ADR 0009). Sipariş ise toplanmadan önce satır ve tahsis ister. Öneri: 03 tek belgeye geçer, ADR 0009 güncellenir; kayıtlı belge türü sayıları korunur (S7).

**Karar:** öneri kabul edildi.

**Çelişki 6 — Alım önerisi formülü.** Plan yalnız satılabilir stoğu düşüyor; yoldaki mal satılabilir sayılmadığı için yeniden aldırılır. Öneri: Eldeki stok = bütün lokasyonların satılabiliri + Yoldaki; Hasarlı, Ayrılanlar ve Gidecekler sayılmaz.

**Karar:** öneri kabul edildi.

**Çelişki 7 — "Eşdeğer grup".** Sözlükte Eşdeğer Grubu yalnız elle kurulan gruptur; plan §7 rapor ve talep toplamada bütün eşdeğerleri kastediyor görünüyor. Öneri: Aynı eşdeğerlik anahtarı ya da aynı elle grup; koşullu eşdeğerler katılmaz. Sözlüğe işlenir.

**Karar:** öneri kabul edildi.

**Çelişki 8 — Bir işlem tek lokasyon.** ADR 0007 ve motor lokasyonlar arası taşımayı reddediyor, raporlar satırda tek lokasyon gösteriyor; transfer iki lokasyona dokunur. Öneri: 06'da ADR ile çözülür (teknik karar); sahibe yalnız S15 sorulur.

**Karar:** öneri kabul edildi.

**Çelişki 9 — Sahipsiz raporlar.** Plan §7'deki Min Altı/Maks Üstü, Hareketsiz Stok, Açık/Eski Muhafazalı, Uyuşmazlıklar, Bulunamayanlar, Süresi Dolan Ayırmalar ne T1 ne T2 teslimat maddesinde. Öneri: T2'ye alındı: 01, 05, 07, 11.

**Karar:** öneri kabul edildi.

**Çelişki 10 — T1 spec "Kapsam dışı".** Bekleyen İşler paneli T2 diye yazıyor; T1-16'da yapıldı. Öneri: T2'de yalnız kalan kaynaklar ve bildirim saklama (13); eski satır tarihsel kayıt olarak kalır.

**Karar:** öneri kabul edildi.
