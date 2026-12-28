# 05 – Bulunamadı ve sayım görevi

Status: ready-for-human
Blocked by: 04, T1-12

## Kapsam

- Toplamada "Bulunamadı / Eksik" işareti; o raf için sayım görevi açılır.
- Raf sayılana kadar önerilerde sona düşer; kalan miktar için başka raf önerilir.
- Sayım ekranında görev listesi; görevden raf sayımı başlar, sayım onayıyla görev kapanır.
- Bulunamayanlar raporu.

## Kabul ölçütleri

- [x] "Bulunamadı" tek başına stoğu değiştirmez.
- [x] Aynı raf için ikinci açık görev oluşmaz.
- [x] Görev Bekleyen İşler'de görünür; raf sayılınca düşer.

## Kararlar

2026-12-22, ayrıntı `../sorular.md`.

- S14: raf kilitlenmez; stok sayıma kadar aynı kalır.
- Çelişki 9: Bulunamayanlar raporu bu iştedir.

## Comments

**2026-12-27 — 04'ten devir (ADR 0017, 0018).**
- `PickListLines.Id` ve `PickListPicks` hazırdır. "Bulunamadı" kendi sütununu ya da tablosunu ekler; stok değiştirmez. Liste satırı bugün yalnız açık ya da toplanmıştır (türetilir).
- Öneri sırasında rafı sona atan parametre bu işte eklenir.

**2026-12-28 — yapılan (ADR 0019; commit 403f665..0ef7689).**
- Toplama satırında "Bulunamadı" ve "Geri al"; A4 listede "Yok" sütunu. Rafa sayım görevi açılır, raf her öneride sona düşer, kalan için başka raf gösterilir.
- `/sayim` "Sayım görevleri (n)" sekmesi, "Sayıma başla"; Bekleyen İşler "Sayım görevi"; `/sayim/bulunamayanlar` raporu ve Excel.
- **Issue metninden farklar.** İşaret yalnız toplama listesinden konur (raftan teslim, Stok Çıkış ve Hızlı İşlem'de yok; Gelenler'de yok). Görevi yalnız görevden başlatılan değil, rafın onaylanan her sayımı kapatır (farksız bitirme dahil); son işaret geri alınınca ve raf pasife alınınca da kapanır. Sona düşen rafın tamamıdır. "Eksik / Bulunamadı" saklanmaz, türetilir; miktar sorulmaz.
- **İncelemede kararlaşanlar.** Yanıtı kaybolan işaret "Yeniden gönder" diye sorulur ve aynen gider; satır için yazılmış miktar önce toplanır ya da kutu temizlenir; rapor tarihleri 2000-2100; görev gerçekten kapanınca toplayanın ekranı da yenilenir; bekleyen rafın sistem miktarı gösterilmez.
- **Son küçük düzeltmeler:** yanıtsız işaret o raftan toplama kaydedilince düşer; rafı işaretli satırlar arasında çok işaretli olan önce yerleştirilir; teslim fişi listesinin tarih süzgeci de 2000-2100 ile sınırlı.
- **Sahipte kalan kontroller:** telefonda bir işaretleme ve "Yok" sütununun gerçek yazıcıda görülmesi (T2-04'ün telefon ve yazıcı kontrolleriyle birlikte).
