# 06 – Kayış profilleri

Status: needs-triage
Blocked by: 05

## Kapsam

- Kayış Profilleri tablosu: profil, tür (klasik / dar / triger / poly-V), yapı (düz / dişli), üst genişlik, yükseklik, varsayılan uzunluk tipi (klasik: Li, dar SP: Lw), Li↔Lw↔La farkları, eş profil (B≈BX, SPB≈XPB koşullu).
- Ana kod: V kayışta profil + uzunluk + uzunluk tipi; trigerde profil + uzunluk + genişlik; poly-V'de kanal sayısı + profil + uzunluk.
- Ayrıştırılacak yazımlar: `SPC 5300 Lw`, `SPC5300`, `B 1350 Li`, `BX 1350`, `17x1350`, `6PK1200`, `1200-8M-30`.
- Uzunluk tipi yazılmazsa profilin varsayılan tipi kullanılır; diğer tiplere tablodaki farklarla çevrilir.
- Kullanıcının ek kod listesindeki kayış satırları (A, B, SPZ, HTD, 8M…) bu tabloya taşınır; malzeme (PU, PVC) ve açık uç (L) kayış eki olarak kalır.
- İnç gösterimi (B53) alternatif kod olarak girilir.

## Kabul ölçütleri

- `SPC 5300 Lw` ile `SPC5300` aynı ana kodu verir.
- `17x1350` araması `B 1350 Li` (düz) ve `BX 1350 Li` (dişli) kartlarını getirir.
- Farklı uzunluk tipiyle yazılmış aynı kayış, tablodaki farka göre aynı ana koda çevrilir.
- Profil tablosu Excel'le içe ve dışa aktarılabilir.

## Bağlam

ADR 0002 · GLOSSARY: Kayış Profili, Uzunluk Tipi
