# Eski pencereden gelen kayıt reddedilir

Durum: kabul edildi (2026-12-31).

İki kişi aynı kaydı açtığında sonra kaydeden, ilkinin değişikliğini sessizce eziyordu.

## Kural

- Düzenleme penceresi açtığı sürümü (ya da değerleri) gönderir. Kayıt o zamandan beri değiştiyse 409: "... siz düzenlerken başka biri tarafından değiştirildi; yeniden açın." (izin ekranlarında "yeniden okuyun"). Yazılan metin durur; liste yeniden okunur, kullanıcı, rol ve cihaz ekranlarında ise yeniden okuma önerilir.
- Sürüm istek denetiminden **önce** karşılaştırılır (kullanıcı değişikliği öğrenir, onun yol açtığı kural hatasını değil); araya giren değişikliği kayıt anı yakalar.
- Sürüm göndermeyen istek kabul edilir (eski sekme, içe aktarım).

## Üç yol

- **SQL `rowversion`:** cari, lokasyon, kategori, marka, birim, ana kod, ana kod eşi, ana kod kuralı, kart istisnası, eşdeğer grubu, muhafaza durumu, stok gerekçesi ve zaten sürümü olan öbür tanımlar (ek, kayış profili).
- **Rafın kendi 8 baytlık sürümü:** yalnız raf düzenlenince değişir. `rowversion` olamaz: sayım aynı satıra `CountLockId` yazar ve açık pencereyi eskitmemelidir. Raf silinirken araya düzenleme girerse silme de 409 alır.
- **Açılan değerleri satır kilidi altında karşılaştırmak:** kullanıcı, rol, izin ve cihaz (`AccessEdits`). Satır sürümü olmaz, çünkü giriş ve cihazın her isteği bu satırlara yazar. **Not (2027-01-02, ADR 0004):** başarısız bir giriş artık ne kullanıcının ne cihazın satırına yazar; doğru giriş cihazın satırına yazar. Kural değişmedi. Eşdeğer grubunun üyeleri de açılan küme ile karşılaştırılır; grubun satırı üyeler hakkında bir şey söylemez.

## Ekranda sürüm

Sürüm taşıyan kayıtlar onu baytlarıyla karşılaştırır (`VersionBytes`). Yoksa aynı rafın iki okuması yeni raf sayılırdı ve cevabı gelmemiş bir toplama iki kez gönderilebilirdi.

## Yöneticiler

Rol, durum ve işyeri ağı değişiklikleri önce Yönetici rolünün satırını, sonra kullanıcınınkini alır. Aynı anda iki yönetici çekilirse ikincisi sonuncu olduğunu görür; son yönetici yitirilmez.

## Bilinen sınırlar

- Cevabı kaybolan bir kayıt yinelenirse, başkası değiştirmiş gibi reddedilir.
- İki yöneticiden biri işyeri ağıyla kısıtlanıp sonra öbürü pasife alınabilir; geriye yalnız kısıtlı bir yönetici kalır.
