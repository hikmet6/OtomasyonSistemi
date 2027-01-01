# 04 – Teklif ekranları

Status: resolved
Blocked by: 03

## Kapsam

- Düzenleyici (`/teklifler/yeni`, `/teklifler/{id}/duzenle`): başlık alanları, satır ızgarası, sağ altta para birimi başına toplamlar; telefonda satır başına kart.
- Müşteri seçiminde "Yeni aday", kişi seçiminde "Yeni kişi".
- Kart seçimi kodu, metni, markayı, birimi, liste fiyatını ve dövizini doldurur; "Alternatif ekle" eşdeğerleri, aramayı ve serbest metni sunar.
- Ayrıntı (`/teklifler/{id}`): durum çipleri, bilgiler, salt okunur ızgara, toplamlar, revizyon seçimi, geçmiş.

## Kabul ölçütleri

- [x] Ekran toplamları `QuoteMath` ile aynıdır; ekranda ayrı hesap yoktur.
- [x] Liste fiyatı temel birimdendir; seçilen birimin katsayısıyla çarpılır.
- [x] Liste fiyatı olmayan yeni satır üstteki satırın dövizini alır.
- [x] Satırlar yukarı ve aşağı taşınır; alternatifler ana satırıyla gider ve "Alt." diye görünür.
- [x] Pasif kart seçilince uyarı çıkar, kayıt engellenmez.
- [x] "Yeni aday" yalnız `Parties.Parties.Manage`, "Yeni kişi" yalnız `Crm.Contacts.Manage` izniyle görünür.
- [x] Bilgi kurlu TL karşılığı kurlarla ve "bilgi amaçlıdır; bağlayıcı kur fatura günündeki kurdur" yazısıyla görünür.
- [x] 375 px telefonda satır girilir; Kaydet ve toplamlara ulaşılır. (Tarayıcıda 375 px genişlikte denendi; gerçek telefonda denenmedi.)
- [x] Kaydedilmemiş değişiklikle çıkışta depodaki mevcut davranış uygulanır.

## Notlar

- 375 px ölçütü açık: telefon için kart düzeni kodda vardır (`app.css`), ama bunu doğrulayan bir test yoktur. Son denetimde (issue 12) tarayıcıda denenir.
