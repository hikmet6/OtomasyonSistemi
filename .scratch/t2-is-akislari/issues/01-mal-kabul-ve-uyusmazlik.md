# 01 – Mal kabul ve uyuşmazlık

Status: needs-triage
Blocked by: T1-05, T1-10, T1-11

## Kapsam

- Gelenler & Mal Kabul ekranı: `MK-000123`; tedarikçi, fatura/irsaliye no, tarih. Durum "Geldi – kontrol bekliyor".
- Satır: ürün (tara/ara; yoksa hızlı yeni kart), belgedeki miktar, sayılan, hasarlı, muhafaza, isteğe bağlı alış fiyatı.
- Kontrol tamamlanınca sağlam miktar Gelenler'e, hasarlı Hasarlı'ya girer (tedarikçili yeni parti). Giriş Tarihi, kontrolün bittiği gün değil malın geldiği gündür.
- Alış fiyatı sonradan: boş fiyat bir kez doldurulur; Yönetici fiyatı her zaman değiştirebilir. Her yazmada kim ve ne zaman, değişiklikte eski değer tutulur.
- İade edilecek mal Hasarlı (ya da Gelenler) alanında bekler; tedarikçiye verildiği gün "iade edildi" işaretlenir.
- Mal kabulsüz hızlı "Alış girişi" yetkili kullanıcı için kalır.
- Uyuşmazlık (eksik/fazla/hasarlı): sorumlu onaylar ya da tedarikçiye iade eder. Uyuşmazlıklar listesi ve raporu.
- Stok Durumu'na "Kontrolde" kolonu (Çelişki 1).
- T1-15 devri: "fiyat maliyet midir" kuralı tek yere (`Inventory.Contracts`) alınır; mal kabul fiyatı yalnız maliyet izniyle görünür.

## Kabul ölçütleri

- Kontrol tamamlanmadan stok değişmez.
- Miktar eşitse belge doğrudan raflamaya geçer; eksikse uyuşmazlık açılır ve stokta sayılan miktar olur.
- Uyuşmazlığı kapanmamış belge kapanmaz; tedarikçiye iade, mal verildiği gün stoktan izli bir hareketle düşer (karar anında değil).
- Partinin Giriş Tarihi malın geldiği gündür; kontrol ertesi gün bitse de değişmez.
- Boş fiyatı ikinci kez doldurmayı yalnız Yönetici (değişiklik olarak) yapabilir; eski değer, kişi ve zaman görünür; stok hareketi güncellenmez.
- Aynı kontrol iki kez gönderilse stok bir kez girer.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S1 (sahip): Giriş Tarihi malın geldiği gün.
- S2 (sahip): boş alış fiyatı sonradan bir kez doldurulabilir; Yönetici her zaman değiştirebilir.
- S3: iade edilecek mal tedarikçiye verildiği güne kadar bekler, o gün stoktan düşer.
- S4: hızlı "Alış girişi" yetkiliye açık kalır.
- S5: sayan kişi belgedeki miktarı görür.
- Çelişki 1, 9: "Kontrolde" açık mal kabul belgelerinden hesaplanır; Uyuşmazlıklar raporu bu iştedir.
- Tasarım kısıtı (brief için, burada tasarlanmaz): fiyat doldurma ve değiştirme bir düzeltme kaydıdır; stok defteri (hareketler) değiştirilemez kalır.
