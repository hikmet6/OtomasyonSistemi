# 14 – Zamanlanmış işler ve saklama süreleri

Status: needs-triage
Blocked by: 09, 13

Sahibin isteği (2026-12-29, S34 cevabında): "Sistemde çeşitli job'lar kurabilir miyim, mesela 12 ayı dolduran dağıtım listesi verilerini sil gibi. Belirleyeceğim saatlerde bu job'lar çalışsa, aynı SAP sisteminde olduğu gibi."

## Kapsam

- "Zamanlanmış İşler" ekranı (Yönetici): iş türü seçilir, sıklık (günlük, haftalık, aylık) ve saat verilir, açılır, kapatılır, "Şimdi çalıştır".
- Çalışma geçmişi: ne zaman, ne kadar sürdü, kaç kayıt, hata metni. Hata alan iş Yönetici'ye görünür.
- İş türleri uygulamayla gelir; kullanıcı bir türün ayarlarını (ör. kaç aydan eski) ve saatini belirler. Serbest SQL ya da betik yazılmaz.
- İlk iş türü: eski dağıtım listelerini silme (varsayılan kapalı; süre sahibin seçimi, ör. 12 ay). Öbür adaylar triage'da belirlenir (okunmuş bildirimler, eski oturum kayıtları).

## Kabul ölçütleri

- İş, İstanbul saatiyle belirlenen saatte bir kez çalışır; sunucu o saatte kapalıysa ne olacağı bellidir ve ekranda yazar.
- Aynı iş aynı anda iki kez çalışmaz; yarıda kalan iş veriyi yarım bırakmaz.
- Silme işi önce kaç kaydın silineceğini gösterir. Stok hareketi, satış, teslim fişi, sevk fişi, mal kabul ve sayım kayıtları hiçbir iş türüyle silinemez.
- Yedek işi bundan ayrıdır (T1-18, sunucuda).

## Kararlar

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
