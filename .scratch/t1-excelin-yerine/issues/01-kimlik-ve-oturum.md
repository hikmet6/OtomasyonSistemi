# 01 – Kimlik ve oturum

Status: needs-triage

## Kapsam

- ASP.NET Core Identity; `identity` şeması ve kendi DbContext'i. Kullanıcı kartı: ad soyad, kullanıcı adı, e-posta, telefon, aktif/pasif.
- Web istemcisiyle aynı origin'de cookie oturumu: giriş, çıkış, oturum süresi. Paylaşılan cihazlar olduğu için "beni hatırla" yok.
- Şifre kuralı, hatalı denemede kilitleme; şifreyi yönetici sıfırlar.
- Kurulumda ilk yönetici hesabının oluşturulması.
- Tüm tablolardaki Created/Updated By/At alanlarını dolduran ortak altyapı (Infrastructure) bu işte kurulur.

## Kabul ölçütleri

- Oturumu olmayan istek `/api/*` uçlarında 401 alır; istemci giriş sayfasına yönlenir.
- Art arda 5 hatalı denemeden sonra hesap kilitlenir (süre ayarlanabilir).
- Şifreler hash'li saklanır; hiçbir uç şifre ya da hash döndürmez.
- Entegrasyon testleri LocalDB'ye karşı çalışır.

## Bağlam

ADR 0004 · GLOSSARY: Rol
