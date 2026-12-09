# 09 – Raflar ve etiketler

Status: needs-triage
Blocked by: 04

## Kapsam

- Raf: lokasyon, serbest kod (sistem kalıp ayrıştırmaz), aktif/pasif; koda göre doğal sıralama (`AA2` < `AA10`).
- Oluşturma: tek tek, liste yapıştırarak, Excel ile; açılış aktarımında eksik raflar otomatik açılır.
- Özel alanlar her lokasyonda sistemce yönetilir ve silinemez.
- QR etiket: içerik `B:<lokasyonKodu>:<rafKodu>`, görünen yazı "MAĞAZA · AB01"; A4 etiket kağıdı şablonu (QRCoder, tarayıcıdan yazdırma).
- Ekran: Lokasyonlar & Raflar (+etiket).

## Kabul ölçütleri

- Aynı lokasyonda aynı raf kodu ikinci kez açılamaz; farklı lokasyonlarda açılabilir.
- Seçilen raflar için A4 etiket sayfası basılır ve iPhone kamerasıyla okunur (manuel test).
- Stoğu olan raf pasife alınamaz.

## Bağlam

GLOSSARY: Raf, Alan, Lokasyon

## Comments

**2026-12-06 — uygulandı (d7bcd4e..19854ec, 8 adım).** Sahip kararları S1–S6 uygulandı. Raflar Inventory modülünde (`inventory` şeması, `InventoryDbContext`); Organization raf bilmez, lokasyonları `Organization.Contracts`, erişimi `Identity.Contracts` ile okur. `Bin` hem Raf hem Alan (`Kind`); benzersiz `(BranchId, Code)`, sıralama `(BranchId, Kind, SortKey)`. `SortKey` = `NaturalCode.SortKey(Code)` ve sütun `Latin1_General_100_BIN2` harmanlamasıyla tutulur ki SQL sırası bellekteki ordinal sırayla aynı olsun (`AA2` < `AA10`). Raf kodu kırpılır, invariant büyütülür, `A-Z 0-9 . -`, 1–20 karakter, harf ya da rakamla başlar; beş alan kodu (`GELENLER`, `GIDECEKLER`, `AYRILANLAR`, `HASARLI`, `YOLDAKI`) rezervedir. `BinCodeRules` ve `BinCodeSeries` brifteki gibi modülde değil `Inventory.Contracts`'ta: ekran da aynı kuralı ve aralık üreticisini kullanıyor. Pasif rafla aynı kodda raf açılmak istenirse ileti "pasif bir raf var; yenisini açmak yerine onu aktifleştirin" der.

Özel alanlar üç yoldan açılır, hepsi tekrar edilebilir: `IBranchCreatedHandler` kancası (lokasyon kaydından sonra; hata günlüğe yazılır, lokasyon yine 201), açılışta tüm lokasyonların taranması ve raf listesi her istendiğinde o lokasyonun onarımı. Her alan ayrı kaydedilir; eşzamanlı ikinci ekleme benzersiz indekse takılır ve yok sayılır. Ayrılanlar her lokasyonda satır olarak vardır; kullanılabilirliği `BinInfo.Enabled` (`Branch.HasReservedArea`). Alan değiştirilemez (400, alan `kind`) ve silinemez (400, alan `bin`).

Stok dikişi: iç `IBinUsage` (`HasStockAsync`, `HasMovementsAsync`), 09'da `NoBinUsage` (`TryAddScoped`; 10 kendi uygulamasını kaydeder). Stoğu olan raf pasife alınamaz (`isActive`), stoğu ya da hareketi olan raf silinemez (`bin`). Testler sahte uygulamayla (`BinUsageApiFactory`) kuralı doğruluyor; gerçek stokla kabul ölçütü 10'dan sonra.

Liste yapıştırma: satır, virgül, noktalı virgül, sekme ayırır; tekrarlar bir kez sayılır ve not düşülür; sınır satır değil **kod** sayısıdır (1000). `dryRun` raporu (Yeni / Zaten var / Geçersiz) ekranda "Kontrol et" ile gösterilir; "Ekle" yalnızca kontrol edilen metin değişmediyse, geçersiz satır yoksa ve en az bir yeni kod varsa açılır; tek `SaveChanges`. Ölçüm (LocalDB): 1000 kod kontrol 178 ms, açma 187 ms, 2005 satırlık liste 59 ms. Aralık üretici (S2): önek + başlangıç–bitiş + hane (`AA` 1–20, 2 hane → `AA01…AA20`), en çok 500.

Etiket: QR içeriği `B:<lokasyon>:<raf>` (`BinLabel`, SharedKernel), görünen yazı lokasyon **kodu** + raf (`MAGAZA · AB01`, S4). QR sunucuda üretilir: QRCoder 1.9.0 (MIT) yalnızca kodlayıcı olarak kullanılır (`QRCodeGenerator` → `ModuleMatrix`), SVG'yi `QrSvg` (Infrastructure) kendisi yazar; QRCoder'ın `SvgQRCode`'u kullanılmadı çünkü paket `System.Drawing.Common`'a bağımlı ve Ubuntu'da GDI'ya dokunan hiçbir yol kalmasın istendi. Hata düzeltme M, sessiz bölge dahil, tek siyah `path`. `POST /bins/labels` istek sırasını korur, tekrarları atar; bilinmeyen kimlik, Yoldaki ve kapalı Ayrılanlar 400 (`binIds`). Yazdırma tarayıcıda: `/raflar/etiket` A4'ü gerçek milimetreyle çizer (hazır 24/21/16/14/12/8'li kâğıtlar ve "Özel"), başlangıç hücresi, kopya, çerçeve; rulo kipi (S3) etiket boyunda sayfa üretir. Ayarlar tarayıcıda (`localStorage`). Kod yazısı genişliğe göre küçülür (taban 10 pt); büyük harf kalın Arial için 0,75 em kabulüyle `GİDECEKLER` 24'lük etikete sığar. 50×30 rulo etikette uzun alan adları iki satıra bölünür.

Yetki (S5): `Inventory.Bins.View` admin dışı tüm başlangıç rollerinde, `Inventory.Bins.Manage` yalnızca Şube Sorumlusu'nda, `Inventory.Bins.PrintLabels` Şube Sorumlusu ve Depo'da. Lokasyon erişimi: görmek için Görüntüle, açmak/değiştirmek için İşlem (`IBranchAccess`, yeni `ListAsync`; yönetici her lokasyonda İşlem). Kod değişince ekran "basılı etiket eski kodu gösteriyor; yeniden basın" uyarır ve tek tıkla etiket sayfasına götürür (S6). Telefonda Raflar ekranı okuma ve ekleme içindir; seçim ve yazdırma bilgisayardan. Seçim oturum belleğinde tutulur: etiket sayfası yenilenirse seçim kaybolur ve sayfa bunu söyler.

**2026-12-07 — inceleme 09 düzeltmeleri (M1–M9).**
- Aynı rafı iki kullanıcı aynı anda silerse ikinci silme 204 döner (raf zaten yok); başkasının sildiği rafı düzenlemek 404 döner, 500 değil.
- `resolve` önce lokasyona bakar: görme yetkisi olmayan kullanıcı, raf orada olsa da olmasa da 403 alır.
- `labels` erişim denetimini kimlik denetiminden önce yapar: kapalı lokasyondaki raf, var olmayan rafla aynı 400'ü alır ("… artık yok ya da lokasyonlarını görme yetkiniz yok …"). Böylece raf kodu ve kimlik denenerek başka lokasyonda ne olduğu öğrenilemez.
- QR testi artık sessiz bölge olmadan kırılıyor. Ayrıca BIN2 sırasını kilitleyen bir API testi eklendi (`A-1 A-2 A-10 A.1 A.10 A1 A2 A10`).
- Aralık üreticisinde numara en fazla 999999, döngü sayarak ilerliyor (taşma yok).
- Telefonda kod değişince çıkan uyarı etiket sayfasını açmaz; "Etiket yazdırma bilgisayardan yapılır." der.
- `IBinDirectory`, alan sorulduğunda eksik alanları listedeki gibi tamamlar.
- Tarayıcıda kayıtlı etiket kâğıdı artık listede yoksa varsayılan 24'lük seçilir ve uyarı gösterilir (sessizce "Özel"e düşmez).

**2026-12-07 — 10'dan sonra.** `NoBinUsage` kaldırıldı, gerçek `BinUsage` kayıtlı (`AddScoped`); `BinUsageApiFactory` testleri sahte uygulamayla çalışmaya devam ediyor. Gerçek bakiyeyle kabul: `RealBinUsageTests` (stoklu raf pasife alınamaz, boşalınca alınır; geçmişi olan raf silinemez). Pasife alma artık önce kaydeder, sonra aynı transaction'da stoğa yeniden bakar; eşzamanlı girişle yarış `StockConcurrencyTests` (e) ile sınandı. Sayım kilidi sütunu (`CountLockId`) 12'de değil 10'da açıldı. Stoklu rafın pasife alınmasının tarayıcı doğrulaması 11'in denetim listesine taşındı (yazma ekranları onunla gelir).

**2026-12-08 — 11'de kapandı.** "Stoklu raf pasife alınamaz" kuralının tarayıcı doğrulaması 11'in kabul listesinde (B-20). Yazma ekranları geldiği için raf artık ekrandan doldurulup boşaltılarak denenebiliyor. Raf seçimi bütün işlem formlarında `B:` etiketini kabul ediyor.

**2026-12-09 — 12'de kapandı.** `Bin.CountLockId`'yi artık sayım koyar ve kaldırır (ADR 0010). Kilitli raf pasife alınamaz ve silinemez. Raflar ekranı ilgili iletiyi gösterir: "Raf sayımda; sayım bitene kadar pasife alınamaz." Raf listesinin doğal sırası (`SortKey`), Sayılmamış raflar listesinin ve "Sonraki raf" düğmesinin yürüme sırasıdır.

**2026-12-09 — 13'te kapandı.** Raf toplu açma Excel'le yapılıyor: şablon `raflar` (`Lokasyon kodu`, `Raf kodu`, `Not`; doğal anahtar `(Lokasyon kodu, Raf kodu)`). Şablon `BinWriter.CreateManyAsync`'i 1000'lik parçalarla kullanır. Var olan raf "Zaten var" olur ve dokunulmaz. İşletemediği lokasyonun satırı hatalıdır. Raf listesi dışa aktarılınca yalnız raflar yazılır (alanlar değil), bu yüzden dosya geri yüklenebilir. 1000 rafta Sayılmamış raflar listesi medyan 4–6 ms sürdü (12'nin sınırı 100 ms).
