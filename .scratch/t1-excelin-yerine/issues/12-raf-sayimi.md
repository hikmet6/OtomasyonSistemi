# 12 – Raf sayımı

Status: needs-triage
Blocked by: 10

## Kapsam

- Raf bazlı döngüsel sayım: sayım başlayınca raftan çıkış kilitlenir; sayım kördür (sistem miktarı gösterilmez); satırda muhafaza durumu girilir.
- Fark onaya düşer; onaylanınca düzeltme hareketleri yazılır ve kilit kalkar.
- Açılış sonrası doğrulama için "henüz sayılmamış raflar" listesi.
- Triage'da netleşecek: sayım sürerken rafa giriş de kilitlensin mi?

## Kabul ölçütleri

- Sayım sürerken o raftan çıkış yapılamaz.
- Onaylanmamış sayım farkı stoğu değiştirmez.
- Sayım farkları raporda görünür.

## Bağlam

GLOSSARY: Sayım, Raf
