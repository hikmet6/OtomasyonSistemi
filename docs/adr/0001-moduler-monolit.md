# Modüler monolit: tek veritabanı, modül başına şema, modüller arası yalnızca Contracts

Sistem 6 kullanıcıyla tek bir VPS'te çalışacak ama Envanter'in ardından CRM, Satın Alma, Satış ve Faturalama modülleri eklenecek; web ve ileride masaüstü uygulaması aynı backend'i kullanacak. Bu yüzden tek bir ASP.NET Core sürecinde çalışan modüler bir monolit kurduk: tek MSSQL veritabanı, her modülün kendi şeması ve DbContext'i. Bir modül başka bir modüle yalnızca onun `*.Contracts` projesi (DTO, arayüz, entegrasyon olayı) üzerinden bağlanır; modüller arası yan etkiler in-process olaylarla ve outbox ile taşınır.

## Considered Options

- **Mikroservisler:** 6 kullanıcı ve tek sunucu için dağıtık işlem, ayrı dağıtım ve ağ hatası yükü getirir; reddedildi.
- **Katmanlı tek proje:** Başta hızlıdır ama modüller zamanla birbirinin tablolarına ve sınıflarına uzanır, sonradan ayırmak pahalılaşır; reddedildi.

## Consequences

- Kurallar `tests/Otomasyon.ArchitectureTests` ile denetlenir: modül → yalnızca SharedKernel, Infrastructure ve `*.Contracts`; Contracts → yalnızca SharedKernel; web projeleri → yalnızca Contracts, SharedKernel ve Web.Ui. **Not (2027-01-01, ADR 0034):** tarayıcıyla masaüstü uygulamasının paylaştığı `Otomasyon.Web.Http` (API istemcileri ve SignalR bağlantısı) eklendi; Contracts, SharedKernel ve Web.Ui'ye başvurabilir, ona yalnız ekranların host'ları başvurabilir.
- Tarayıcıda çalışan Blazor WebAssembly istemcisi sunucu kodu ve veri erişim paketleri (EF Core, SqlClient, Identity) taşıyamaz; istemciyle sunucu arasındaki sözleşme Contracts projeleridir.
