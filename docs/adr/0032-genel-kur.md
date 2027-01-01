# Genel Kur yalnız bir öneridir

Durum: kabul edildi (2027-01-01).

Dövizli fiyat yazan herkes kuru başka yerden bakıp yazıyordu; aynı gün aynı firmada farklı kurlar çıkıyordu.

## Kural

- Genel kuru yönetici girer (USD ve EUR, 1 birimin kaç TL olduğu). Kur yazılan her yerde "Genel kur: 41,20 (01.01.2027)" diye görünür; "Kullan" kutuya yazar, isteyen başka kur yazar.
- **Kendiliğinden kaydedilmez.** Siparişte ve satışta "Kullan"a basılmadıkça ya da kur yazılmadıkça kur boş kalır ve "Kur yok" görünür (ADR 0018).
- Yalnız son girişin yapıldığı iki pencerede kutu dolu açılır: "Kur gir" ve kuru boş bir satışın "Fiyatı düzelt"i. Kullanıcının yazdığının ya da boşalttığının üstüne gelmez. "Kur gir" yalnız yazılmış kurları değiştirecekse kutu boş açılır; yoksa tek basış onları ezerdi.
- Kur bugün (İstanbul günü) girilmemişse yine önerilir, ama uyarı rengiyle: "bugünün kuru değil". Hiç girilmemişse bir şey görünmez.
- **Para birimi değişince kur kutusu her zaman boşalır**: "Kullan"la gelen de, elle yazılan da, kayıttan okunan da. Kur tek bir para biriminindir; dolar için yazılan kur euronun kuru olamaz. Kendiliğinden dolan kutuya, kullanıcı kura dokunmadıysa, yeni para biriminin genel kuru gelir.

## Kayıt

- Organization modülünde, yalnız eklenen `org.GeneralRates`: güncellenmez, silinmez (tetikleyici reddeder). Yanlış kurun ardından doğrusu girilir.
- Geçerli kur, para biriminin **en son yazılan** satırıdır (artan `Id`), saate bakılmaz: aynı anda girilen iki kurdan her okuyan aynısını görür.
- Sınırlar fiyatın kuruyla aynıdır; önerilen her kur kaydedilebilir. TL'ye kur girilmez.
- Yazma ve geçmiş `Organization.Rates.Manage` iznidir (başlangıçta yalnız Yönetici). Son kurları giriş yapmış herkes okur.
- Öbür modüller `IGeneralRateDirectory` ile okur; hiçbiri kuru bir kayda kendiliğinden yazmaz.

## Yapılmayanlar

- TCMB'den çekilmez: kuru firma belirler.
- Hiçbir tutar TL'ye çevrilmez.
- Canlı sinyal yoktur; ekran kuru açılınca, açık kalan sayfa yeni bir kur kutusu açılınca en çok beş dakikada bir okur.
