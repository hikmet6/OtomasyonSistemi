# 04 – Teklif ekranları

Status: ready-for-agent
Blocked by: 03

## Kapsam

- Düzenleyici (`/teklifler/yeni`, `/teklifler/{id}/duzenle`): başlık alanları, satır ızgarası, sağ altta para birimi başına toplamlar; telefonda satır başına kart.
- Müşteri seçiminde "Yeni aday", kişi seçiminde "Yeni kişi".
- Kart seçimi kodu, metni, markayı, birimi, liste fiyatını ve dövizini doldurur; "Alternatif ekle" eşdeğerleri, aramayı ve serbest metni sunar.
- Ayrıntı (`/teklifler/{id}`): durum çipleri, bilgiler, salt okunur ızgara, toplamlar, revizyon seçimi, geçmiş.

## Kabul ölçütleri

- [ ] Ekran toplamları `QuoteMath` ile aynıdır; ekranda ayrı hesap yoktur.
- [ ] Liste fiyatı temel birimdendir; seçilen birimin katsayısıyla çarpılır.
- [ ] Liste fiyatı olmayan yeni satır üstteki satırın dövizini alır.
- [ ] Satırlar yukarı ve aşağı taşınır; alternatifler ana satırıyla gider ve "Alt." diye görünür.
- [ ] Pasif kart seçilince uyarı çıkar, kayıt engellenmez.
- [ ] "Yeni aday" yalnız `Parties.Parties.Manage`, "Yeni kişi" yalnız `Crm.Contacts.Manage` izniyle görünür.
- [ ] Bilgi kurlu TL karşılığı kurlarla ve "bilgi amaçlıdır; bağlayıcı kur fatura günündeki kurdur" yazısıyla görünür.
- [ ] 375 px telefonda satır girilir; Kaydet ve toplamlara ulaşılır.
- [ ] Kaydedilmemiş değişiklikle çıkışta depodaki mevcut davranış uygulanır.
