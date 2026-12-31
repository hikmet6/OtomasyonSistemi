# 02 – Aday müşteri

Status: ready-for-agent
Blocked by: 01

## Kapsam

- Parties'te `IsCandidate` alanı; aday ve müşteri birlikte olamaz.
- Cari penceresi: "Müşteri / Aday müşteri / Müşteri değil" ve tedarikçi kutusu.
- "Müşteriye çevir" (liste satırı ve Firma Kartı, `Parties.Parties.Manage`, onaylı).
- Cariler: "Aday" çipi ve süzgeci; aramada `role=candidate` ve `role=quotable` (müşteri ya da aday).
- Excel'de "Aday" sütunu.
- Sözleşme: `PartyReference.IsCandidate`, `IPartyConversion.MakeCustomerAsync`.

## Kabul ölçütleri

- [ ] Aday, müşteri seçilen ekranlarda görünmez; satış ve sipariş onu reddeder.
- [ ] Rolsüz seçicilerde (Hareket Geçmişi, Süresi Dolan Ayırmalar, satış raporları) yalnız aday olan kart çıkmaz; aday tedarikçi çıkar.
- [ ] Müşteri işaretlemek adaylığı kaldırır; müşteriyi aday yapmak 400 alır.
- [ ] Perakende aday yapılamaz.
- [ ] Cari kaydetme ve içe aktarım adaylığı kendiliğinden silmez.
- [ ] İçe aktarım: sütun ya da boş hücre durumu korur; Müşteri=Evet adayı müşteri yapar; ikisi de Evet satır hatasıdır; Müşteri=Hayır adayı aday bırakır; sütunsuz eski dosya yüklenir.
- [ ] Dışa aktarılan dosya değişmeden geri yüklenince satırlar "Aynı" çıkar.
- [ ] `MakeCustomerAsync` yinelenebilir, başka alan değiştirmez ve Cariler canlı sinyalini yayar.
