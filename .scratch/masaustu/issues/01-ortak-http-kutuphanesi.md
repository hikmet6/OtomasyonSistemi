# 01 – Ortak HTTP kütüphanesi

Status: resolved
Blocked by: yok

## Kapsam

- Yeni `src/Web/Otomasyon.Web.Http` (`net10.0`).
- `ApiHttp`, bütün `Http*Client`'lar, `SessionExpiryHandler` ve SignalR taşıması `Web.Client`'tan buraya taşınır; davranış değişmez.
- `Web.Client`'ta kalanlar: yönlendirici, çerezli `AuthenticationStateProvider`, JS uyarlamaları, `wwwroot`.
- Mimari testleri yeni projeye genişletilir.

## Kabul ölçütleri

- [x] Tarayıcı uygulaması eskisi gibi çalışır; bütün testler yeşildir.
- [x] SignalR istemci paketine yalnız `Web.Http` başvurur.
- [x] Taşınan istemcilerin `Web.Client`'ta ikinci bir kopyası kalmaz.
- [x] Mimari testi yeni projenin sınırlarını denetler.
