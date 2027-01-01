# CRM ayrı bir modüldür; ilgili kişi ve aktivite cariye kimlikle bağlanır, aday cari kartının bir durumudur

Durum: kabul edildi (2027-01-01).

CRM için firma kartında ilgili kişiler, elle girilen aktiviteler ve kaydı olmayan firmaya teklif gerekiyordu (issue 01, 02; sahip kararı S38).

## Modül

- `Otomasyon.Modules.Crm` ve `.Contracts`, `crm` şeması, kendi DbContext'i. Öbür modüllere yalnız sözleşmeleriyle bağlanır (ADR 0001); onların kimlikleri düz sütundur.
- İlgili kişiler (`crm.Contacts`) ve aktiviteler (`crm.Activities`) cariye `PartyId` ile bağlanır.

## İlgili kişi ve aktivite

- Kişi silinmez, pasife alınır; alanları boşaltılabilir (KVKK).
- Telefon, e-posta ve not ayrı izinle görülür (`Crm.Contacts.Details`; kişiyi düzenleyebilen `Crm.Contacts.Manage` de görür).
- Aktivitede kişinin adı yazıldığı anki haliyle saklanır. Silme gizleyerektir; metin, kişi adı ve kişi bağı boşaltılır (KVKK). Tarihli görev ve hatırlatma yoktur.

## Aday

- Aday, Parties'teki cari kartında `IsCandidate` durumudur; `IsCandidate` ve `IsCustomer` birlikte olamaz.
- Aday müşteri olmadığı için müşteri seçicileri ve sipariş denetimi onu kendiliğinden reddeder.
- Müşteri olmak adaylığı kaldırır: elle, "Müşteriye çevir" ile ya da tekliften açılan ilk siparişle (`IPartyConversion.MakeCustomerAsync`). Aday da müşteri de olmayan kart çevrilmez; çağıran bunu sonuçtan ayırır.
- Müşteri olmuş kart, müşteriliği kaldırılsa da bir daha aday olmaz. Kartta iki kalıcı bilgi durur: `WasCustomer` ve `WasSupplier`; rol ilk kaydedildiğinde yazılır, hiç silinmez. Var olan kartlarda göç, o günkü rollerden doldurur; rolü daha önce kaldırılmış kart bilinemez.

## Considered Options

- **Kişi ve aktiviteleri Parties'e koymak.** Reddedildi. Cari kartı öbür modüllerin ortak kaydıdır; CRM'in kayıtları ve izinleri kendi modülünde durur.
- **Adayı CRM'de ayrı bir kayıt yapmak.** Reddedildi. Müşteri olunca kimlik değişir, teklifler ve kişiler taşınırdı.
- **Adayı `IsCustomer` açık bir müşteri yapıp işaretlemek.** Reddedildi. Müşteri isteyen her ekran ve denetim ayrıca değişirdi.

## Consequences

- **Kalıcı biçimler:** `LiveTopic.PartyCrm = 14`; aktivite türleri Telefon=1, Ziyaret=2, E-posta=3, Not=4.
- Rolü olmayan cari seçicileri, hiç tedarikçi olmamış adayı ayrıca dışarıda bırakır.
- Aktivite metni serbesttir; kişisel veri izni onu kapsamaz. Alanın altında hassas veri yazılmaması ipucu durur.
