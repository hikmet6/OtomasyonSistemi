# 04 – Lokasyon ve cari

Status: needs-triage
Blocked by: 02

## Kapsam

- Organization: Firma (her kayıtta CompanyId) ve Lokasyon (Mağaza/Depo tipi, izinli IP listesi, Ayrılanlar alanı açık mı).
- Lokasyon açılınca Inventory modülü o lokasyonun özel alanlarını (Gelenler, Gidecekler, Ayrılanlar, Hasarlı, Yoldaki) bir entegrasyon olayıyla oluşturur.
- Parties: minimal Cari kartı (kod, unvan, tür, VKN/TCKN, vergi dairesi, telefon, e-posta, adres, müşteri/tedarikçi işaretleri, aktif).
- Yazdıkça cari arama ucu; Cari Kartlar ekranı.
- 02'den devralınan: kullanıcı × lokasyon erişimi (Görüntüle / İşlem). Kayıt Identity modülünde (`UserBranchAccess`), lokasyon kimlikleri Organization.Contracts üzerinden doğrulanır; diğer modüller erişimi Identity.Contracts'taki bir arayüzle sorar (ör. `IBranchAccess.CanOperateAsync(userId, branchId)`).

## Kabul ölçütleri

- Mağaza ve Depo 1 tanımlanabilir; ikisinde de özel alanlar otomatik bulunur.
- Yönetici bir kullanıcıya lokasyon bazında Görüntüle ya da İşlem erişimi verebilir; olmayan bir lokasyon kimliği reddedilir.
- Cari araması 3 harften sonra 300 ms altında öneri döner.
- VKN 10, TCKN 11 hane olarak doğrulanır.

## Bağlam

GLOSSARY: Lokasyon, Alan, Cari
