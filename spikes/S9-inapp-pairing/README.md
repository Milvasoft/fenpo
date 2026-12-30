# S9: Bluetooth eşleşmesi Fenpo'nun penceresinde

## Hedef

Telefonda Fenpo olmadan bağlanmanın en zor adımı Windows Ayarlar'a gidip dönmek (DECISIONS #28 bunun denenmesini istiyordu). İki soru:

1. `DeviceInformationCustomPairing` ile Fenpo içinden yapılan eşleşme, Ayarlar'daki gibi klasik **ve** LE kaydını birlikte kuruyor mu? ANCS ve MAP için ikisi de gerekli (S1, S2).
2. PC kendini "ANCS isteyen aksesuar" olarak yayınlayabiliyor mu (servis solicitation, bölüm `0x15`)? Olursa iPhone, PC'yi kendi Bluetooth listesinde gösterir ve eşleşme telefondan başlar.

## Yapılanlar

`PairingSpike/`: paketlenmemiş .NET 10 konsol uygulaması, dış bağımlılık yok.

```bash
dotnet run --project spikes/S9-inapp-pairing/PairingSpike -- --probe
dotnet run --project spikes/S9-inapp-pairing/PairingSpike -- --solicit
dotnet run --project spikes/S9-inapp-pairing/PairingSpike
```

## Sonuç (29 Aralık 2026, telefonsuz)

- Adaptör: klasik, LE, çevre birimi ve merkez rolleri var; genişletilmiş reklam yok; klasik secure connections yok, LE'de var.
- **Windows solicitation yayınını kabul etti:** `BluetoothLEAdvertisementPublisher` durumu `Waiting` → `Started`, hata yok. RESEARCH.md bu alanın Windows'ta yasak olduğunu yazıyordu; en azından bu makinede (Windows 11, 10.0.26300) API reddetmiyor.
- Yayının havada gerçekten bu veriyi taşıdığı **ölçülmedi**; `Started` tek başına bunu göstermez.

## Telefonla denenecekler

| # | Adım | Bakılacak | Sonuç |
|---|---|---|---|
| 1 | `--solicit` süresini uzatıp nRF Connect ile (başka bir telefon) tara | Reklamda `0x15` bölümü ve ANCS UUID'si var mı | — |
| 2 | Aynı anda iPhone'da Ayarlar > Bluetooth | PC "Diğer aygıtlar"da görünüyor mu | — |
| 3 | Görünüyorsa oradan eşleş | Klasik kayıt da oluşuyor mu, ANCS geliyor mu, MAP izni soruluyor mu | — |
| 4 | Parametresiz çalıştır, iPhone Bluetooth sayfası açıkken seç | iPhone uygulamasız bulunuyor mu; iki kayıt da oluşuyor mu, kaç saniye sürüyor | — |
| 5 | 4'ü bir Android telefonla ve farklı bir adaptörle tekrarla | Aynı mı | — |

## Karar

Ürün koduna geçmedi. 4 olumluysa sihirbazdaki "Windows Ayarlar'ı aç" adımı Fenpo'nun kendi listesiyle değişir; 2 ve 3 de olumluysa iPhone tarafından başlatma eklenir. Olmazsa bugünkü yol (#28, #49) kalır.
