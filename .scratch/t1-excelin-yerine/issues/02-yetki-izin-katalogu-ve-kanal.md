# 02 – Yetki: izin kataloğu, roller, kişisel izin, kanal

Status: needs-triage
Blocked by: 01

## Kapsam

- Kodda tanımlı izin kataloğu (`Modül.Özellik.İşlem`), açılışta veritabanına senkronlanır; ekranda Modül › Özellik › İşlem ağacı. Uygulamaya giriş de bir izindir (`System.Login`).
- Rol izinleri ve kişisel izinler (Ver / Engelle), her biri kanal bazında (Telefon / Bilgisayar / Masaüstü uygulaması).
- Etkin izin = rollerden gelenler + Ver − Engelle (Engelle kazanır); "Etkin izinler" görünümü her iznin kaynağını gösterir.
- Lokasyon erişimi: Görüntüle / İşlem.
- Uçlarda izin kontrolü (policy) ve lokasyon kapsamı kontrolü; satış fiyatı ve maliyet görme izinleri yoksa bu alanlar yanıtlarda gizlenir.
- Başlangıç rolleri ve varsayılan izin setleri: Yönetici, Şube Sorumlusu, Satış Personeli, Depo Personeli.
- Ekranlar: Kullanıcılar, Roller & İzinler, Kişisel İzinler.

## Kabul ölçütleri

- Rol izni + kişisel Engelle → istek reddedilir.
- Yalnızca Telefon kanalında verilen izin Bilgisayar kanalında reddedilir.
- Bir lokasyonda yalnızca Görüntüle yetkisi olan kullanıcı orada stok hareketi yapamaz.
- Katalogda olmayan bir izin anahtarı role ya da kullanıcıya atanamaz.

## Bağlam

ADR 0004 · GLOSSARY: Rol, İzin, Kişisel İzin, Kanal
