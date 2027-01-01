# 01 – İlgili kişiler ve aktiviteler (firma kartı)

Status: resolved
Blocked by: yok

## Kapsam

- Crm modülü (`crm` şeması, `.Contracts`, birim testleri).
- `/cari-kartlar/{id}` Firma Kartı: başlık (unvan, kod, tür, Müşteri/Tedarikçi/Pasif çipleri, izin varsa detaylar), İlgili Kişiler ve Aktiviteler bölümleri. Cariler listesinde ad karta gider; düzenleme penceresi listeden ve karttan açılır.
- İlgili kişi: ad (zorunlu), görevi, cep, telefon, e-posta, not; "Pasife al".
- Aktivite: tür, İstanbul günü ve saati, isteğe bağlı kişi, metin; düzeltme ve gizleyerek silme.
- İzinler `Crm.Contacts.View/Details/Manage`, `Crm.Activities.View/Manage`; canlı konu `PartyCrm = 14`.
- Not ve metin alanlarının altında hassas kişisel veri yazılmaması ipucu.

## Kabul ölçütleri

- [x] Her bölüm yalnız kendi görme izni olana görünür ve sunucu izinsiz isteği reddeder.
- [x] Details ya da Manage izni olmayan kullanıcıya cep, telefon, e-posta ve not yanıtta boş gelir.
- [x] Kişi silinemez; pasife alınır ve alanları boşaltılıp kaydedilebilir.
- [x] Aktivite varsayılan olarak şimdiki anı taşır; küçük saat payından ileri tarih reddedilir.
- [x] Başka carinin kişisi aktiviteye bağlanamaz; kişinin adı yazıldığı haliyle saklanır.
- [x] 4000 karakterden uzun ya da boş metin reddedilir.
- [x] Liste yeniden eskiye sıralı ve sayfalıdır; silinen kayıt görünmez; düzeltilen "düzenlendi" diye kimin ne zaman olduğunu gösterir.
- [x] Aynı anahtarla yinelenen ekleme aynı kaydı döndürür; eski sürümle kaydetme 409 alır.
- [x] Mimari ve koruma testleri yeni modülle yeşildir.
