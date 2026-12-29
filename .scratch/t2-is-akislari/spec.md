# T2 – "İş akışları"

## Amaç

Mal girişi, sipariş, toplama, transfer ve sayım işleri sistemde belgeyle yürüsün; kime ne satıldığı ve ne alınması gerektiği görülsün. T1'in basit giriş/çıkış, ince ayırma ve raf sayımı üzerine kurulur.

2026-12-21 sahip kararı: canlıya geçiş T2 sonrasına ertelendi.

Kaynaklar: onaylı plan `docs/plan/envanter-mvp-plani.md` (§5, §6, §7, Ekranlar, Teslimat planı), terimler `GLOSSARY.md`, kararlar `docs/adr/0001`–`0015`, T1 issue'larındaki T2 devirleri. Sahip soruları ve bulunan çelişkiler: `sorular.md`.

## Sahip kararları (2026-12-22)

Ayrıntı ve denetleyicinin öneriye göre kapattığı sorular: `sorular.md` (10 çelişkinin önerisi de kabul edildi).

- S1: Giriş Tarihi malın geldiği gün.
- S2: boş alış fiyatı sonradan bir kez doldurulur; Yönetici her zaman değiştirebilir (izli; stok defteri değişmez).
- S7: Ayırma/Sipariş tek belge, yeni seri `MS-`; eski `AYR-` numaraları kalır.
- S8: elde olmayan ürüne sipariş alınır; eksik "bekleyen", mal gelince uyarı.
- S11: her teslim numaralı fiş; "teslim alan" isteğe bağlı.
- S15: Yoldaki mal teslim alınana kadar gönderenin; belgeyi iki taraf görür.
- S16: transfer eksiği yolda görünür; sorumlu karar verir.
- S20: dağıtımda satış, "teslim edildi" işaretlenince.
- S24: eski satış aktarılmaz; geçmiş sıfırdan birikir.
- S26: "okundu" kişiye bağlı.

## İş maddeleri

| No | İş | Bağımlı olduğu |
|---|---|---|
| 01 | Mal kabul ve uyuşmazlık | T1-10, T1-11, T1-05 |
| 02 | Raflama listesi | 01 |
| 03 | Müşteri siparişi ve tahsis | T1-11 |
| 04 | Toplama listesi, Gidecekler ve teslim | 03 |
| 05 | Bulunamadı ve sayım görevi | 04, T1-12 |
| 06 | Transfer ve sevk fişi | 02, 04 |
| 07 | İkmal önerisi ve min/maks raporu | 06, T1-13 |
| 08 | Başka lokasyondan karşılama ve depodan getir | 04, 06 |
| 09 | Dağıtım listesi ve rafa geri al | 04, 08 |
| 10 | Dönemsel tam sayım | 05 |
| 11 | Satış miktar raporları ve diğer raporlar | 01, 04, 05, T1-15 |
| 12 | Satış hızı ve alım önerisi | 06, 11 |
| 13 | Bildirimler ve Bekleyen İşler | 02, 04, 05, 06, 09, T1-16, T1-17 |
| 14 | Zamanlanmış işler ve saklama süreleri (sahip, 2026-12-29) | 09, 13 |

Sıra numara sırasıdır. 03, 01–02'den bağımsız ilerleyebilir. **Canlıya geçiş ayrı bir T2 işi değildir:** T1-18 olarak kalır ve 14'ten sonra, T2'nin son adımı olarak yapılır.

## Her belge işinde ortak (ayrıca tekrar edilmez)

- Stok yalnız `IStockPosting` üstünden yazılır; `MovementKind`, `DocumentKind` ve `LiveTopic` sayıları yeniden numaralanmaz, yenisi eklenir.
- İzinler (kanal ve lokasyon denetimli), `ScreenCatalog`, Liste / Ayrıntılı Liste, Excel'e aktarım, telefonda 375 px kullanım.
- Canlı güncelleme (`LiveRefresher`), Bekleyen İşler sayacı ve Hareket Geçmişi'nde belge kodu (`reporting.Documents`) o işin parçasıdır.
- Onaylı belge silinmez, gerekçeyle iptal edilir; hata ters hareketle düzeltilir.

## Bitti sayılır

- Mal kabul → raflama → sipariş → toplama → Gidecekler → teslim akışı ile depo → mağaza transferi iPhone ve bilgisayarda uçtan uca yürütülür.
- Satış raporları teslim ve tezgah satışlarını doğru verir; alım önerisi örnek veriyle elle hesapla aynı çıkar.
- Tahsisli mal izinsiz satılamaz; stok hiçbir akışta eksiye düşmez.
- Mimari, birim ve LocalDB entegrasyon testlerinin hepsi yeşildir.
- Ardından canlıya geçiş (T1-18) yapılır.

## Kapsam dışı (sonraki fazlar)

CRM, Satın Alma (satın alma siparişi ve "Tedarikte" kolonu), Satış ve Faturalama (e-İrsaliye dahil), müşteri iadesi belgesi, cari hesap, araç/şoför kaydı, masaüstü uygulaması.
