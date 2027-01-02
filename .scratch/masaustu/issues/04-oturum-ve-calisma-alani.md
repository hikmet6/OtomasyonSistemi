# 04 – Oturum ve çalışma alanı

Status: resolved
Blocked by: 01, 02

## Kapsam

- `src/Desktop/Otomasyon.Desktop.Core` (`net10.0`, WPF yok) ve `tests/Otomasyon.Desktop.Tests`.
- Token ile giriş istemcisi; cihaz token'ını saklama arayüzü; hatırlanan kullanıcı adları.
- Çalışma alanı ve sekme modeli; canlı bağlantı paylaşımı; ayar modeli.

## Kabul ölçütleri

- [ ] Oturum token'ı yalnız bellektedir; hiçbir dosyaya yazılmaz.
- [ ] Hatırlanan kayıtta yalnız kullanıcı adı vardır ve silinebilir.
- [ ] En çok 3 çalışma alanı, alan başına en çok 12 sekme olur.
- [ ] Ana Sayfa ilk sekmedir ve kapatılamaz; açık ekran menüden yeniden seçilince o sekmeye gidilir.
- [ ] Gizli çalışma alanı kilitlidir; dönüş yeniden giriş yapar ve eski token silinir.
- [ ] 401 alan çalışma alanı kilitlenir; aynı kişi girince aynı sekmeler durur.
- [ ] Oturum sonu yalnız o oturuma bağlıdır: eski token için geç gelen 401, ondan sonra açılan oturumu kilitlemez (neden: 10 numaralı maddenin 2. noktası).
- [ ] Çalışma alanı başına tek hub bağlantısı vardır; olaylar arayüz iş parçacığına aktarılabilir.
- [ ] Gizli sekme canlı sinyal almaz; yeniden gösterilince, yalnız bir şey kaçırdıysa, bir kez `Resumed` alır (ADR 0036). Bunu masaüstü kendisi yükseltir: ortak taşıma (`SignalRLiveTransport`) `Resumed`'ı hiç yükseltmez. Bağlantının kesik ya da durdurulmuş olduğu süre de kaçırılmış sayılır; `LiveUpdates`'in 2 saniyelik `MergeWindow`'u içinde kaçırılan da kaybolmaz.
- [ ] Kilitlenen çalışma alanının canlı bağlantısı durur; aynı kişi dönünce yeniden başlar.
- [ ] Gerçek API host'una karşı token ile giriş `tests/Otomasyon.IntegrationTests` içinde sınanır.
- [ ] Mimari testleri `Desktop*` sınırlarını denetler.

## Comments

- 2027-01-02: Yapıldı. Yukarıdaki kutular tek tek işaretlenmedi.
