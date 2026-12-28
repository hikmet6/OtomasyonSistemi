# 04 – Toplama listesi, Gidecekler ve teslim

Status: ready-for-human
Blocked by: 03

## Kapsam

- Siparişten toplama listesi: raf, parti, muhafaza, miktar önerisi (akıllı seçim); çalışan değiştirir. Telefon ve A4.
- Toplanan mal Gidecekler'e siparişe bağlı girer.
- Gidecekler & Teslim ekranı: kısmi teslim; teslim edilen miktar satış olarak düşer.
- Her teslim (kısmi olan da) numaralı bir teslim fişidir; "teslim alan" adı isteğe bağlı.
- Toplanmamış sipariş tezgahta raf seçilerek doğrudan teslim edilebilir.
- Toplama listesi 06 ve 08'in de kullanacağı biçimde kurulur (kaynağı herhangi bir belge).

## Kabul ölçütleri

- [x] Öneriden farklı raf/miktar toplanabilir ve kayıtta görünür.
- [x] Toplanan miktar tahsisten düşer; Satılabilir iki kez azalmaz.
- [x] Kısmi teslimden sonra kalan Gidecekler'de siparişe bağlı durur.
- [x] Teslim müşteriyle kaydedilir ve ters hareketle geri alınabilir.
- [x] Her teslimin ayrı fiş numarası vardır; teslim alan boş bırakılabilir.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S11 (sahip): her teslim numaralı fiş; "teslim alan" isteğe bağlı.
- S12: tezgah satışı toplama listesi istemez, bugünkü gibi doğrudan.
- S13: sipariş toplanmadan tezgahta tek adımda (raf seçilerek) teslim edilebilir.
- Çelişki 3: toplama listesi sipariş, transfer ve depodan getir içindir; anlık çıkışlar doğrudan kalır.
- S28 (sahip, 2026-12-27): siparişsiz tezgah satışı da numaralı teslim fişi alır.
- S29 (sahip, 2026-12-27): teslim ederken fiyat girilmez; fiyat siparişte ya da satışta girilir ve belgedeki fiyat satışa yazılır; yetkisi olan açık belgede ve yazılmış satışta (izli düzeltme) değiştirir.

## Comments

**2026-12-22 — 02'den devir.** Raflama ayrı tablodadır (`PutawayLists`, `PutawayListLines`); toplama listesi kendi tablolarını açar, ortaklaştırma ihtiyacı bu işte değerlendirilir.

**2026-12-22 — 03'ten devir (ADR 0016).**
- Sipariş'in raftan doğrudan teslimi (S13) bu iştedir; o zamana kadar Ayrılanlar'da malı olmayan Sipariş teslim edilemez.
- Fiyatı miktar eklemeden tek başına düzeltme bu işe bırakıldı.
- Toplama ve teslim sipariş belgesiyle yazılır: kendi malını raftan alan hareket kendi tahsisini tüketir, ek iş gerekmez. Gidecekler'deki belge bakiyesi "belge alanındaki" sayılır.
- Raftan doğrudan teslim geri alınınca tahsisin geri yazılıp yazılmayacağı burada kararlaştırılır (bugünkü motorda miktar bekleyene döner).

**2026-12-27 — yapılan (ADR 0017, 0018; commit c43ebdd..88231c5).**
- **Toplama.** Siparişin tahsisli miktarı için `TL-` listesi (`/toplama`, telefon, kağıttan giriş, A4), `Pick` hareketiyle Gidecekler'e; gerekçeyle listeyi kapatma, Excel.
- **Teslim.** Gidecekler ekranı (`/gidecekler`), kısmi teslim, toplanmamış siparişin raftan teslimi, Gidecekler'deki malın rafa dönüşü ve iptali. Her teslim ve tezgah satışı `TF-` fişi alır (`/teslim-fisleri`, A4, Excel).
- **Fiyat.** Teslimde fiyat alanı yok; açık belgede "Fiyat düzenle", yazılmış satışta izli düzeltme ve yeni `Inventory.Price.Change` izni.
- **Kararlar (uygulamada).** Elle kapatılan liste toplama geri alınsa da açılmaz. Liste yalnız tahsisli miktarı planlar, kaynak başına tek açık liste. Raftan teslim geri alınınca tahsis geri yazılır; geri almanın siparişi büyütmesi sınırlıdır (ADR 0016).
- **İncelemede bulunup düzeltilenler.** İki rafa dönüş her sırayla geri alınır ve geri alma aynı malı iki kez verdirmez (E-1, E-9, E-10, P-24); iki kez gönderilen form ve yanıtı kaybolan toplama ikinci kez yazılmaz; satıştan sonra form sonraki satışa fiyat, müşteri ya da raf taşımaz; yalnız lotu olan malda parti adlandırılır; raf önerisi yalnız malın çıkacağı lokasyondandır; fiş ve liste dışa aktarımı tek snapshot'tandır; reddedilen teslim fiş ve sipariş numarası tüketmez. Son motor denetiminde E-12 (küçük): 5xx yanıtı "yanıtlandı" sayılıyordu, bir toplama iki kez yazılabiliyordu; artık sonuç belirsiz sayılır ve aynı istek aynı anahtarla yeniden gönderilir.
- **Tarayıcıda bulunup düzeltilenler.** Telefonda açılan seçim listeleri ekranın dışına taşıyordu ve "Geri al" gerekçesi seçilemiyordu (T2-04'ten eski hata); "Fiyat düzenle" kaydedilemiyordu; fiş firma adını yazmıyordu; iptal penceresi malın alanını yanlış söylüyordu; basılı fişte imza satırları, her sayfada belge numarası ve İPTAL; küçük ekran ve dokunma hedefi düzeltmeleri.
- **Testler:** toplam 3594; 3582 geçti, 12 atlandı.
- **Sahipte kalan kontroller:** iPhone tuş takımında virgül, toplama listesi ve teslim fişinin gerçek yazıcıda A4 baskısı, iPhone kamerasıyla toplama (T1-18).
- **Yapılmayan:** daha eski Inventory dışa aktarımları (sipariş, sayım, mal kabul, raflama) snapshot'sız sayfalanır; 320 px genişlikte sağ sütundaki tarih seçici 14 px taşar.
