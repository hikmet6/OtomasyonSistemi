# Zamanlanmış işler ayrı `Jobs` modülündedir; iş türünü modül verir, silinmemesi gereken kayıtlar testle korunur

Durum: kabul edildi (2026-12-31).

T2 issue 14. Sahip, SAP'deki gibi saati belirlenen işler istedi (S34 cevabı). İlk iki iş eski kayıtları siler.

## Modül ve iş türü

- Yeni modül `Jobs` (`Otomasyon.Modules.Jobs` + `.Contracts`, şema `jobs`, kendi DbContext'i ve göçü `InitialJobs`): zamanlama, çalıştırma, geçmiş, uçlar. Başka modülün tablosunu bilmez.
- Bir modül iş türünü `Jobs.Contracts`'taki `IScheduledJob` ile verir. Inventory yalnız bu projeye başvurur (ADR 0001).
- Tür uygulamayla gelir; anahtarı saklanır ve **hiç değişmez**. En çok bir tam sayı ayarı vardır. Serbest SQL ya da betik yoktur.
- **Tür başına tek zamanlama.** Kaydedilmemiş tür kapalı görünür (her gün 03:00, varsayılan süre). Kaldırılmış türün satırı yok sayılır.

## Zaman

- Gün ve saat İstanbul saatidir; sıklık günlük, haftalık ya da aylık (ayın 1-28'i).
- Sunucu saatinde kapalıysa iş, açılınca **bir kez** çalışır (kaç saat kaçmış olursa olsun). 5 dakikadan geç başlayan çalışma geçmişte "geç" görünür.
- Kaydetmek sonraki zamanı **şimdiden** hesaplar. Bu yüzden saati geçmiş ama henüz başlamamış bir işi kaydetmek o kaçan çalışmayı atlar. İş açmak eski zamanları yakalamaz.

## Bir kez çalışma

- Kilit: `sp_getapplock` (`jobs:{anahtar}`), **havuzsuz kendi bağlantısında**, çalışma boyunca tutulur; süreç ölünce kilit de biter. Arkasında `IX_JobRuns_Running` benzersiz indeksi (iş başına tek "çalışıyor" satırı).
- Vakti gelen işin kilidi doluysa: "çalışıyor" satırı **varsa** bu zaman atlanır (kuyruğa girmez); **yoksa** vakit gelmiş olarak kalır (kilit bir anlığına tutuluyordur).
- Kilidi alan, ölmüş çalışmanın satırını "Yarıda kaldı" yapar.
- **Yarıda kalan ya da hata alan çalışma kendiliğinden yinelenmez.** Kalanı sonraki planlı çalışma ya da "Şimdi çalıştır" siler.
- Satırını yitiren çalışma (kilidi kopmuş, başkası "Yarıda kaldı" yazmış) o partiden sonra durur ve satırın üstüne yazmaz; geçmişteki sayı bu durumda en çok bir parti eksik kalır.

## Silme

- İki iş de **varsayılan kapalıdır**:

| Anahtar | Ne siler | Süre | Parti |
|---|---|---|---|
| `inventory.distribution-lists` | kapalı dağıtım listeleri (`ClosedAt`'e göre) | 1-120 ay, başlangıç 12 | 100 liste |
| `inventory.notifications` | bildirimler ve okundu bilgileri (`CreatedAt`'e göre) | 30-3650 gün, başlangıç 90 | 500 bildirim |

- Önizleme, parti seçimi ve `DELETE` **tek koşulu** kullanır. Sınır, İstanbul gününün başından süre kadar geridir ve çalışma başında sabitlenir.
- Her parti ayrı, kısa bir işlemdir; yarıda kalan çalışma belgeleri bütün bırakır. Açık liste ne kadar eski olursa olsun silinmez.
- Silmeden önce sayı gösterilir: ayarın yanında, işi açarken ya da süreyi kısaltırken onayda ve "Şimdi çalıştır"da. Sayı okunamazsa hiçbir şey yapılmaz.

## Korunan kayıtlar

`RetentionGuardTests` bütün kayıtlı işlere uygulanır:

- Her iş sildiği tabloları, **basamaklı gidenler dahil**, bildirir (`EmptiedTables`); test bunu gerçek yabancı anahtarlardan doğrular.
- Stok hareketi ve bakiyesi, satış ve fiyat düzeltmesi, teslim fişi, sevk fişi, mal kabul, sayım, sipariş, toplama, raflama, ürün ve cari tabloları **korunandır**: hiçbir iş bildiremez.
- Her iş eski kayıtlar üstünde çalıştırılır; her iş bir şey silmiş olmalı, bildirdiği tablolar dışında satır sayısı değişmemelidir.
- **Yeni bir tablo sınıflandırılmadan test geçmez** (korunan, bir işin sildiği ya da açık "öbür tablolar" listesi).
- **Korunan liste, bir iş testten geçsin diye asla kısaltılmaz.**

## Kullanıcı, izin, görünürlük

- Çalışmanın geçerli kullanıcısı yoktur (isteğin bağlamı taşınmaz). Elle başlatanın kimliği çalışma satırında saklanır.
- İzin `Jobs.Schedules.Manage`, yalnız Yönetici: ekran (`/zamanlanmis-isler`), uçlar (`/api/jobs`) ve sayaç.
- Hata bildirimi **saklanmaz**: Bekleyen İşler'de "Hata alan zamanlanmış iş" sayacıdır (açık olup son çalışması hata alan ya da yarıda kalan iş). Sonraki iyi çalışmayla ya da iş kapatılınca gider.
- Canlı konu `LiveTopic.Jobs = 12` (**numarası değişmez**): kaydetme, çalışmanın başı ve sonu.

## Considered Options

- **Hangfire ya da Quartz.** Reddedildi. İki iş ve tek sunucu için ek paket, kendi tabloları ve ayrı bir pano fazla.
- **Cron ya da SQL Server Agent.** Reddedildi. Sahip saati ekrandan seçemez; Express'te Agent yoktur.
- **Serbest SQL işi.** Reddedildi. Defter ve belgeler silinebilirdi; korunan kayıt testle güvenceye alınamazdı.
- **Modülü Inventory'nin içine koymak.** Reddedildi. Sonraki modüllerin işleri Inventory'ye bağlanmak zorunda kalırdı.

## Consequences

- Tür anahtarları, sıklık, tetikleyici ve durum numaraları ve konu numarası geri alınamaz.
- `Down` yalnız zamanlamaları ve çalışma geçmişini kaybeder; silinen kayıtlar geri gelmez, tek yol yedektir. Gece yedeği işlerden **önce** alınmalıdır (T1-18).
- Ölçüm (tek geliştirme makinesi, yanında bir yazıcı): 45.600 bildirim 4,0 sn'de (92 parti, en yavaşı 149 ms; yanındaki en yavaş yazma 51 ms), 4.874 liste 2,2 sn'de (49 parti, en yavaşı 107 ms). Dolu partilerde SQL Server alt tabloyu bir süre kilitleyebilir. `ClosedAt` indeksi gerekmedi.

Kabul edilen sınırlar:

- Yeniden deneme yoktur.
- Silinen sayı ekranda çalışma bitince görünür; çalışırken kendiliğinden ilerlemez.
- İki sunucu aynı anda ve gerçek bir SQL Server yeniden başlatması denenmedi.
- Sunucu saati yanlışlıkla çok ileriye alınırsa gereğinden fazlası silinir.
- Geçmiş silinmez (günde birkaç satır).
