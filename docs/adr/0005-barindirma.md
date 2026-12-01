---
status: superseded by ADR-0006
---

# Barındırma: tek Windows VPS, IIS ve SQL Server 2025 Express, İstanbul veri merkezi

Kullanıcı Windows barındırma istedi ve maliyet önemli. Sistem hosting.com.tr VPS Medium'da (4 vCPU, 4 GB RAM, 100 GB NVMe; 24 ay peşin aylık $7,99) çalışacak: Windows Server 2019, IIS, SQL Server 2025 Express ve Let's Encrypt sertifikası (win-acme, otomatik yenileme). Uygulama `stok.<firma>.com.tr` adresinde yayınlanır. Veri merkezi olarak İstanbul seçilir; müşteri ve cari bilgileri yurt içinde kalır (KVKK) ve gecikme düşer. Geliştirmede aynı motorun LocalDB sürümü (SQL Server 2025) kullanılır.

## Considered Options

- **Linux VPS (aynı .NET + SQL Server):** Lisans maliyeti olmaz ama sağlayıcının sunduğu Linux imajları eski (Ubuntu 20.04'ün standart desteği 2025'te bitti; AlmaLinux 8) ve kullanıcı Windows yönetimini tercih ediyor; reddedildi.
- **Small paket (2 GB):** Windows Server, IIS ve SQL Server birlikte sığmaz; reddedildi.

## Consequences

- SQL Server Express sınırları: veritabanı başına 50 GB, arabellek belleği 1.410 MB. Ürün fotoğrafları veritabanında değil sunucu diskinde tutulur.
- Sağlayıcının ücretsiz yedeği haftalık ve erişimsizdir; gece yedeği şifrelenip sunucu dışına ayrıca gönderilir.
- .NET 10 desteği Kasım 2028'de, Windows Server 2019 desteği Ocak 2029'da biter; 2028'de bir sonraki LTS sürümüne ve yeni bir Windows Server'a geçiş planlanmalıdır.
- VPS, geliştirme süresince boşa ödeme yapılmasın diye T1 canlıya geçmeden yaklaşık iki hafta önce alınır; o zamana kadar iPhone kamera testleri geliştirme bilgisayarından geçici bir HTTPS tüneliyle yapılır.
