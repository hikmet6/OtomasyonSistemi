# "Bulunamadı" stoğu değiştirmez: rafa bir sayım görevi açar; raf sayılana kadar her öneride sona düşer

Durum: kabul edildi (2026-12-28).

T2 issue 05: toplarken malı rafta bulamayan ya da eksik bulan çalışan bunu söyleyebilmelidir. Sahip kararı S14: raf kilitlenmez, stok sayıma kadar aynı kalır. Çelişki 9: Bulunamayanlar raporu bu iştedir. ADR 0010 sayımı kör tutar ve sayımı açıldığı anda rafı kilitler.

## İki tablo

- **`CountTasks`** (raf başına iş): raf, lokasyon, açan, kapanış türü (`CountTaskCloseKind`), kapatan sayım. Süzgeçli benzersiz indeks rafta tek açık görev tutar. Kod serisi yoktur; görev rafıyla anılır.
- **`ShelfMisses`** (raf eksik kaydı): görev, liste ve satır, raf, ürün, muhafaza, parti, eksik / toplanan / sistemdeki miktar, işaretleyen, geri alan. Görevde satır başına tek canlı işaret vardır. Miktarları sunucu hesaplar; çalışandan sayı istenmez. "Eksik / Bulunamadı" saklanmaz: satır o raftan mal almışsa **Eksik**, almamışsa **Bulunamadı**'dır.

## İşaret

- **Yalnız toplama listesinden**, listenin lokasyonundaki bir **Raf** için (`POST /api/picking/{id}/misses`; Gelenler'de işaret yoktur). İzni `Inventory.PickList.Execute` ve lokasyonda İşlem erişimidir; yeni izin yoktur.
- **Stok, tahsis, Satılabilir, raf kilidi ve hareket değişmez.** Liste satırının kalanı da değişmez, liste kendiliğinden kapanmaz.
- Kimlik işlem anahtarındandır. Satırın açık görevde canlı işareti varsa yanıt odur; kalan ya da sistem miktarı artık sıfır olsa da.
- **"Geri al"** (`…/misses/{missId}/withdraw`) görev açıkken yapılır; canlı işareti kalmayan görev kapanır.

## Kapanış

- **Rafın Onaylandı olan her sayımı açık görevi kapatır** (`Counted`): farklı onay, hareketsiz onay, farksız bitirme; görevden ya da elle, işaretten önce ya da sonra başlatılmış olsun. Sayımın kendi transaction'ında yazılır. İptal, "Yeniden say" ve Onay bekliyor kapatmaz.
- Son işaret geri alınınca `Withdrawn`, raf pasife alınınca `BinClosed`. Elle "görevi kapat" yoktur.

## Öneri sırası

- **Açık görevi olan raf her öneride sona düşer** (`PickOrder.Sort`: istenen lokasyondan hemen sonra): liste açılışı ve ayrıntısı, `/api/stock/suggest`, motorun rafsız seçimi. Raf dışlanmaz; başka yerde mal yoksa yine önerilir. Düşen rafın tamamıdır, yalnız işaretlenen ürün değil.
- **İşaretleyen satıra o raf bir daha önerilmez**; başka yer yoksa "Raf seçin" yazar. Aynı üründe rafı işaretli satırlar öbür satırlardan önce yerleştirilir.
- Ekran bu rafın sistemdeki miktarını söylemez, "Raf sayım bekliyor" yazar; sayım kör kalır.

## Kilit sırası

Raf → liste satırı (paylaşımlı, işarette) ya da sayım (kapanışta) → görev → işaret. Tahsis ve bakiye kilidi alınmaz; motor açık görevleri kilitsiz okur (RCSI).

## Considered Options

- **Görevi `CountSession` başlığına durum olarak eklemek** (ADR 0010'un öngördüğü). Reddedildi. Sayım açıldığı anda rafı kilitler (S14) ve sayan onu okur; görev ise sayım başlamadan vardır.
- **İşaretin stoğu düşürmesi.** Reddedildi (S14). Miktarı sayım söyler.
- **Yalnız işaretlenen ürünü sona atmak.** Reddedildi. Plan "o raf" der; sayım da raf sayımıdır.

## Consequences

- **Kalıcı biçimler:** iki tablo ve `CountTaskCloseKind` 1/2/3. Yeni `MovementKind`, `DocumentKind`, `LiveTopic`, kod serisi ya da izin yoktur. Göç `AddCountTasks` var olan satıra dokunmaz; geri alınırsa işaret geçmişi kaybolur.
- **Canlı:** işaret ve geri alma `Picking` (lokasyonla, belge kimliği boş) ve `Counts` yayınlar. Sayım ya da pasife alma bir görevi gerçekten kapatınca ikisi de yayınlanır; toplayanın sayımları görmesi gerekmez.
- **Ekranlar:** `/sayim` "Sayım görevleri (n)" sekmesi (miktar göstermez), Bekleyen İşler "Sayım görevi" (yalnız açık sayımı olmayan görevler), `/sayim/bulunamayanlar` raporu ve Excel'i (`Inventory.Counts.Differences`; dışa aktarım `Inventory.Bins.Export`, tek SNAPSHOT). Rapor Envanter'den okunur, Reporting view'i yoktur; tarih süzgeci 2000-2100 dışını reddeder.

## T2-10 ile değişenler (ADR 0023)

- **Gelenler'de de işaret konur** (toplama listesinden); görev, sona düşme ve kapanış raftaki gibidir. Başka alanda işaret yoktur.
- Alan sayımının onayı yalnız **bitirmeden önce açılmış** görevi kapatır: alan onay beklerken açıktır ve sonradan konan işaretin malını sayım görmemiştir.
