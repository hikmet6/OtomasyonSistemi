# 14 – Stok Giriş ve Stok Çıkış: cevabı gelmeyen kayıt, lokasyon değiştirip dönünce iki kez işlenebilir

Status: needs-triage

Lokasyon düzeltmesinin son kontrolünde bulundu (2027-01-02); düzeltilmedi. Eski kusur: düzeltmeden önceki kodda (35ec4e78) da aynı sonuç ölçüldü. **Canlıya geçişten önce karar verilecek.**

- **Nasıl olur:**
  1. Bir lokasyonda Kaydet'e basılır, kayıt işlenir ama cevabı gelmez (ağ koptu).
  2. Başka lokasyon seçilip yine Kaydet'e basılır. Bu kayıt reddedilir ya da onun cevabı da gelmez.
  3. İlk lokasyona dönülür. Form aynen durur ama "Sunucu yanıt vermedi" uyarısı yoktur.
  4. Kaydet'e basılınca aynı kayıt yeni bir anahtarla gider; sunucu onu yeni kayıt sayar. Mal iki kez işlenir.
- **Ölçüldü:** Geçici bir ekran testiyle, iki sayfada ve iki halde de (ret, kayıp cevap): uyarı yok, anahtar başka. İki kez işleme bundan çıkarıldı; veritabanında ve gerçek tarayıcıda denenmedi.
- **Olmadığı hal:** 2. adımda Kaydet'e basılmazsa ve öbür lokasyonun rafları henüz gelmediyse uyarı ve anahtar korunur.
- **Neden:** İki sayfada bütün lokasyonlar için tek anahtar tutucu (`IdempotencyKeyHolder`) var ve yalnız son kaydı hatırlar (`StockEntryPage.razor`, `StockExitPage.razor`, `keys`). Raf Taşı, Muhafaza Değiştir ve Hasarlı'da her lokasyonun kendi tutucusu var (`UnansweredForms.cs`).
- **Olası yol (karar verilmedi):** Bu iki sayfada da lokasyon başına anahtar tutucu ve son cevap.
- **Akraba, yalnız okundu:** Hızlı İşlem'de de tek tutucu var ve lokasyon değişince form boşalır; cevabı gelmeyen kayıttan sonra başka lokasyonda kayıt yapılıp ilk lokasyonda aynı mal yeniden girilirse yeni anahtar alır. Hasarlı'da aynı lokasyonda başka satır açmak, cevabı gelmeyen satırın anahtarını düşürür.
