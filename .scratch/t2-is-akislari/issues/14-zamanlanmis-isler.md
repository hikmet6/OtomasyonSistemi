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
