# 14 – Zamanlanmış işler ve saklama süreleri

Status: ready-for-human
Blocked by: 09, 13

Sahibin isteği (2026-12-29, S34 cevabında): "Sistemde çeşitli job'lar kurabilir miyim, mesela 12 ayı dolduran dağıtım listesi verilerini sil gibi. Belirleyeceğim saatlerde bu job'lar çalışsa, aynı SAP sisteminde olduğu gibi."

## Kapsam

- "Zamanlanmış İşler" ekranı (Yönetici): iş türü seçilir, sıklık (günlük, haftalık, aylık) ve saat verilir, açılır, kapatılır, "Şimdi çalıştır".
- Çalışma geçmişi: ne zaman, ne kadar sürdü, kaç kayıt, hata metni. Hata alan iş Yönetici'ye görünür.
- İş türleri uygulamayla gelir; kullanıcı bir türün ayarlarını (ör. kaç aydan eski) ve saatini belirler. Serbest SQL ya da betik yazılmaz.
- İlk iş türü: eski dağıtım listelerini silme (varsayılan kapalı; süre sahibin seçimi, ör. 12 ay). Öbür adaylar triage'da belirlenir (okunmuş bildirimler, eski oturum kayıtları).

## Kabul ölçütleri

- [x] İş, İstanbul saatiyle belirlenen saatte bir kez çalışır; sunucu o saatte kapalıysa ne olacağı bellidir ve ekranda yazar. (`JobScheduleCalculatorTests.The_hour_is_Istanbul_time`, `JobEngineTests.A_due_job_runs_once_and_gets_the_next_time`, `JobEngineTests.Missed_times_make_one_late_run`, `JobScreenTests.The_rule_about_a_closed_server_is_written`)
- [x] Aynı iş aynı anda iki kez çalışmaz; yarıda kalan iş veriyi yarım bırakmaz. (`JobEngineTests.Two_passes_at_once_make_one_run`, `JobEngineTests.A_held_lock_stops_a_second_run`, `JobStorageTests.Only_one_running_row_per_job`, `JobEndpointTests.A_run_while_it_runs_is_refused`, `JobEngineTests.A_running_row_without_a_lock_is_marked_interrupted`, `RetentionJobTests.A_stop_between_batches_leaves_whole_documents`)
- [x] Silme işi önce kaç kaydın silineceğini gösterir. Stok hareketi, satış, teslim fişi, sevk fişi, mal kabul ve sayım kayıtları hiçbir iş türüyle silinemez. (`RetentionJobTests.Preview_counts_what_the_run_deletes`, `JobScreenTests.Switching_on_or_shortening_asks_with_the_count`, `JobScreenTests.Run_now_asks_with_the_saved_count_and_sends_the_row_version`, `JobScreenTests.Without_the_count_nothing_is_asked_and_nothing_runs`, `RetentionGuardTests.Each_job_empties_exactly_the_tables_it_declares`, `RetentionGuardTests.No_job_touches_any_other_table`)
- [x] Yedek işi bundan ayrıdır (T1-18, sunucuda). (Test yoktur: yedek diye bir iş türü yoktur; T1-18'e not yazıldı.)

## Kararlar

**Sahibine sorulmadan verilen kararlar** (hepsi sonradan veriye dokunmadan değiştirilebilir; açık soru yok). Ayrıntı ADR 0027.

- İki iş de **kapalı** gelir; siz açmadan kendiliğinden hiçbir şey silinmez.
- Başlangıç ayarı: her gün 03:00; kapalı dağıtım listeleri 12 ay (1-120), bildirimler 90 gün (30-3650).
- Açık dağıtım listesi silinmez. Sayım kayıtları ve cihaz kayıtları için iş yoktur.
- 5 dakikadan geç başlayan çalışma "geç" sayılır. Sunucu vakti gelen işe 30 saniyede bir bakar.
- Silme partilerle yapılır (100 liste, 500 bildirim).
- Çalışma geçmişi silinmez; sayfada 20 satır görünür. Hata alan ya da yarıda kalan iş kendiliğinden yeniden denenmez.
- Her iş türünün tek zamanlaması vardır.
- Silinen sayı iş bitince görünür.
- "Şimdi çalıştır" kapalı işte de çalışır ve sonraki planlı zamanı değiştirmez.
- Ekranı yalnız Yönetici görür (`Jobs.Schedules.Manage`).

## Comments

**2026-12-29 — 09'dan devir (ADR 0022).**
- Bir dağıtım listesi SQL ile satırlarıyla birlikte silinebilir: `inventory.DistributionLists`'ten silinince `DistributionListOrders` ve `DistributionListItems` basamaklı gider. Listeye hiçbir tablo, görünüm ya da hareket bağlanmaz; sipariş, teslim fişi ve hareket değişmez, numara yeniden verilmez (`DistributionListTests.A_closed_list_deleted_in_the_database_takes_nothing_else_with_it_and_its_number_does_not_come_back`).
- İş yalnız **kapalı** listeleri silmelidir (yaş `ClosedAt`'ten). Açık liste işle silinmez.
- Liste varken `AddDistributionLists` geri alınmaz (50008).

**2026-12-30 — 10'dan devir (ADR 0023).** Eski bir tam sayım silinirse `CountRoundShelves` satırları basamaklı gider, sayımlara dokunulmaz. Ters yön kapalıdır: `CountRoundShelves.CountId` → `CountSessions` `Restrict`'tir; eski sayımlar temizlenecekse önce onları gösteren tam sayımlar silinmelidir (`Persistence/CountRoundModel.cs`). Yukarıdaki kabul ölçütü bugün sayım kayıtlarının hiçbir işle silinmemesini ister; bu değişecekse sahibine sorulur. Yalnız bitmiş (`ClosedAt` dolu) tam sayım silinmelidir.

**2026-12-30 — 11'den devir (ADR 0024).** Satış raporları saklanan toplam tutmaz; her okumada hareketlerden hesaplanır. Temizlenecek yeni bir kayıt yoktur.

**2026-12-30 — 12'den devir (ADR 0025).** Alım Önerisi hiçbir şey saklamaz; temizlenecek kayıt yoktur. Bir iş öneriyi hesaplayacaksa `PurchaseQueries.RowsAsync` (Reporting, iç sınıf) bütün satırları tek SNAPSHOT'ta verir ve kullanıcı lokasyonuna bakmaz.

**2026-12-31 — 13'ten devir (ADR 0026).**
- Eski bildirimler `inventory.Notifications.CreatedAt`'e göre silinebilir (indeks `IX_Notifications_CreatedAt`). `NotificationReads` satırları basamaklı gider; belgelere dokunulmaz.
- Ekranlar 30 günü gösterir: saklama süresi **en az 30 gün** olmalı.
- Başarım (sunucu incelemesi, 50.000 satır, 35.000'i okuyanın lokasyonunda): 10.000 okunmamış "mal geldi" varken sayı yaklaşık 0,3 s, hepsi okununca 0,17 s, sayfa yaklaşık 10 ms, "Tümünü okundu say" 0,33 s. Silinmedikçe tablo büyür. Sayı okunurken SQL Server birincil anahtarı tarar; `(BranchId, Id)` indeksinde `CreatedAt` yoktur. Silme işi yapılmayacaksa indekse yeniden bakılmalı.

**2026-12-31 — yapıldı (ADR 0027; commit f5193cd..709155b).**

Ekran **Zamanlanmış İşler** (`/zamanlanmis-isler`, Sistem grubu): her iş için kart (durum, plan, sonraki ve son çalışma), ayar penceresinde o an silinecek sayısı, onaylar, "Şimdi çalıştır", çalışma geçmişi. API `/api/jobs`, yeni modül `Jobs` (göç `InitialJobs`, şema `jobs`), canlı konu `LiveTopic.Jobs = 12`, izin `Jobs.Schedules.Manage`, Bekleyen İşler'de "Hata alan zamanlanmış iş". İş türleri: "Eski dağıtım listelerini sil" ve "Eski bildirimleri sil".

**Bilinen sınırlar.** ADR 0027'de; en önemlileri: yeniden deneme yoktur, sunucu saati yanlışlıkla çok ileri alınırsa gereğinden fazlası silinir, iki sunucu ve gerçek SQL Server yeniden başlatması denenmedi.

Tam test (31.12.2026, 709155b): 5901 test, 5889 geçti, 0 hata, 12 çalıştırılmadı (elle açılan başarım testleri). Entegrasyon testleri üç grup halinde doğrudan çalıştırıldı.

**Tarayıcı denetimi (31.12.2026, test verisiyle; 375, 1024, 1366 px).** Doğru: silinecek sayı, süre aralığı ve onaylar; "Şimdi çalıştır" ve planlı çalışmayla 120 dağıtım listesi ve 700 bildirim silindi, öbür bütün iş tablolarının satır sayısı değişmedi; geç çalışan iş; hata alan iş zilde göründü; eskimiş ayarla işlem reddedildi; sayı okunamayınca hiçbir şey yapılmadı; ikinci sayfa canlı güncellendi. Küçük bulgular düzeltme turunda giderildi. Gerçek veri sonra geri yüklendi.

**Düzeltmelerden sonra (709155b), gerçek verinin ayrı bir kopyasında.** 9 Aralık yapısındaki veritabanı ilk açılışta bugünkü yapıya hatasız yükseldi, kayıt sayıları korundu. 375 ve 1024 px'te geçmişin hata alan, yarıda kalan ve geç satırları okunur; Esc soruyu "Vazgeç" gibi kapatır; yanıtı kaybolan kaydetme "kaydedilmiş olabilir" der ve kart yeni ayarı gösterir. Öbür düzeltmeler yalnız testle denetlendi.
