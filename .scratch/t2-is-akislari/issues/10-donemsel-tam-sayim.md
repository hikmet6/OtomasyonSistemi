# 10 – Dönemsel tam sayım

Status: ready-for-human
Blocked by: 05

## Kapsam

- Lokasyon düzeyinde sayım oturumu: kapsam (raflar), ilerleme, kör sayım, raf raf inceleme ve onay (yalnız sayılan raf kilitlenir, satış sürer) (`CountSession` genişler, ADR 0010).
- Gelenler ve Hasarlı sayımı.
- Belgeye bağlı alanların (Ayrılanlar, Gidecekler) nasıl doğrulanacağı triage'da netleşir.

## Kabul ölçütleri

- [x] Sayılmayan raf kendiliğinden sıfırlanmaz; oturum eksikleri gösterir. (`CountRoundTests.Ended_with_places_not_counted_it_asks_first_and_changes_no_stock`)
- [x] Onaylanmamış fark stoğu değiştirmez. (`CountAreaApproveTests.A_shelf_still_stays_locked_until_its_approval_and_keeps_no_result_before_it`, `CountAreaApproveTests.A_cancel_opens_the_area_and_leaves_no_result`)
- [x] Birden çok kişi aynı oturumda ayrı raflar sayabilir. (`CountRoundTests.Two_people_count_two_shelves_and_the_progress_counts_both`)

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S22: yalnız o an sayılan raf kilitlenir; raf raf onaylanır, satış sürer.
- S35 (sahip, 2026-12-29): b — her tam sayım numara alır (`TS-000001`).
- S36 (sahip, 2026-12-29): a — Ayrılanlar ve Gidecekler'i program listeler, gözle bakılır, kontrol kaydedilmez.

## Comments

**2026-12-28 — 05'ten devir (ADR 0019).**
- Tam sayım `CountSession`'ın onay yollarını kullanırsa sayım görevleri kendiliğinden kapanır; ayrı bir onay yolu açılırsa `CountTaskStore.CloseAsync` çağrılır.
- Gelenler sayımı gelince Gelenler'de "Bulunamadı" işareti değerlendirilir.

**2026-12-30 — yapıldı (ADR 0023; commit 167a2be..321b82f).**
- **Gelenler ve Hasarlı sayımı**: aynı sayım ekranı; alan yalnız sayılırken kilitli, fark bitiş anına göre saklanır. Gelenler'de "Bulunamadı".
- **Tam sayım** (`/sayim?sekme=tam`, `/sayim/tam/{id}`, `/api/count-rounds`): `TS-` numarası, yer durumları ve ilerleme, "Sıradaki raf" ve "Sonraki onay", belge malı kontrolü bağlantıları, Excel (`tam-sayim`).
- **Onaylayan**: alanda belgede ya da yolda olan mal ve bitirmeden sonraki hareketler; fazla satırında "Sistemde ayrıca".
- Göç `AddCountRounds` (tam sayım varsa geri dönüş 50009 ile reddedilir; sıradaki boş numara 50010). Yeni hareket türü, canlı konu ve izin yok.

**İncelemede kararlaşanlar.**
- Sayanın iletisi Gelenler'de yalnız raflanmayı bekleyen malın sayılmasını ister.
- Alan onayı, sayımdan sonra kaydı düzeltilen ya da girişi yapılan (yeniden girilen belge dahil) malda reddedilir.
- Bitirme, kullanıcıya gösterilen sayılmayan yer sayısını onaylatır.
- "Sonraki onay" tam sayım olmadan da vardır.

**Kabul edilenler.** ADR 0023 "Kabul edilen sınırlar".

**Denendi.** Tarayıcıda numaralı tam sayım 264 yerde iki kullanıcıyla. Gelenler ve Hasarlı sayımı 1024 ve 375 pikselde: sayılırken mal kabulün reddi, sayımdan sonra bitirilen ve iptal edilip yeniden girilen mal kabulde onayın reddi, eskimiş ekran, "Yeniden say", kaybolan onay yanıtında tek hareket, Gelenler'de "Bulunamadı". Son kodda tam test: 5190 test, 5178 geçti, 12 atlandı. Gerçek telefon, yazıcı ve ekran okuyucuda denenmedi.
