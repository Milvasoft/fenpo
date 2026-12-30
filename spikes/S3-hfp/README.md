# S3: HFP ile arama, PC'den ses

## Hedef

`PhoneLineTransportDevice` ile iPhone'un HFP rolünü almak, bir `PhoneLine` elde etmek ve aramayı PC'den başlatıp yanıtlamak; sesi PC'nin hoparlörü ve mikrofonundan geçirmek. RESEARCH §4'teki "`RequestAccessAsync` güncel Windows 11'de çalışıyor mu" sorusunu cevaplamak.

## Yapılanlar

- `HfpSpike/`: konsol uygulaması. `Package/AppxManifest.xml` ile paketlenir: `uap10:Subsystem="console"`, `FenpoS3` çalıştırma takma adı, yetenekler `phoneCall`, `runFullTrust`, `phoneLineTransportManagement` (kısıtlı), `bluetooth`.
- `Register-Package.ps1`: derler ve çıktı klasörünü gevşek (loose) paket olarak kaydeder (Geliştirici Modu gerekir). Sonra `FenpoS3` komutu exe'yi paket kimliğiyle çalıştırır.
- Akış referans uygulamalarla (MYSTRAVIL/klangbruecke, shrimqy/Sefirah) aynı: `GetDeviceSelector` → `FromId` → `RequestAccessAsync` → `RegisterApp` → `IsRegistered` → `ConnectAsync` → `PhoneCallManager.RequestStoreAsync` → `RequestLineWatcher` → `PhoneLine.DialWithResultAsync` / `PhoneCall.AcceptIncomingAsync`.
- Ek teşhis: LAF durumu (geçersiz bir token'la, hiçbir şeyi açmadan), `RegisterAppForUser`.

```powershell
.\spikes\S3-hfp\Register-Package.ps1
FenpoS3
```

Kaldırmak için: `Get-AppxPackage Fenpo.Spikes.S3Hfp | Remove-AppxPackage`.

## Sonuç (16 Ekim 2026, Windows 11 26H2 build 26300 Insider, iPhone 13)

| Adım | Sonuç |
|---|---|
| Paket kimliği (gevşek kayıt, imzasız, Geliştirici Modu) | Var |
| `PhoneLineTransportDevice` seçicisi | iPhone'un HFP Audio Gateway servisi bulundu |
| `AudioRoutingStatus` | İlk çalıştırmada `CanRouteToLocalDevice`, sonrakilerde `CannotRouteToLocalDevice` |
| LAF `phonelinetransportdevice_v1` | **`Unavailable`**: kilit var, açılmamış |
| `RequestAccessAsync` | `Allowed` |
| `RegisterApp` | Hata yok, ama **`IsRegistered` false kalıyor** |
| `RegisterAppForUser` | `UnauthorizedAccessException` (beklenen; çok kullanıcılı uygulama yeteneği yok) |
| `ConnectAsync` | `False` |
| `PhoneLine` | iPhone için hat **oluşmadı**. Görünen tek hat WhatsApp masaüstünün VoIP hattı (`canDial=False`) |

Elenenler:

- **Rolü başka bir uygulamanın tutması.** Phone Link'te iPhone yok, `PhoneExperienceHost` kapalıydı. iPhone iki taraftan kaldırılıp yeniden eşleştirildi ve ilk iş `FenpoS3` çalıştırıldı (belgeye göre kayıt, cihaz kaldırılınca silinir). Sonuç aynı.
- **`RequestAccessAsync` eksikliği** (klangbruecke'nin asıl hatası). Çağrılıyor, `Allowed` dönüyor.
- **Konsol ve MTA iş parçacığından çağırmak.** `FenpoS3 ui`, kaydı görünür, ön planda ve STA UI iş parçacığındaki bir WinForms penceresinden yapıyor (`foreground=True`). Sonuç aynı.
- **Gevşek ve imzasız kayıt.** `Build-SignedMsix.ps1` ile kendinden imzalı (`CN=Fenpo Development`, Güvenilir Kişiler'e eklendi) gerçek bir MSIX kuruldu (`SignatureKind=Developer`, `C:\Program Files\WindowsApps`). Sonuç aynı.
- **Windows tarafında HFP'nin kapalı olması.** `Hfp\HandsFree Enabled=1` (HFP 1.7), `BTAGService` çalışıyor, "bugiphone Hands-Free HF" cihazı `OK`.

Bu dört eleme ile en güçlü açıklama, Windows sürümü veya LAF oldu. Bunu kesinleştirecek ayırt edici deneme: aynı API'yi kullanan hazır bir uygulamanın (Microsoft Store'daki Thy Phone ya da Sefirah) bu makinede iPhone aramasını PC'ye alıp alamadığına bakmak. O da alamıyorsa sorun Windows'ta; alabiliyorsa bizim kodda.

Kalan açıklama: bu Windows sürümünde `PhoneLineTransportDevice` kaydı LAF kilidine bağlı. Sefirah, 22000 ve üzerinde LAF'ı atlıyor ve Windows 11'de çalıştığını söylüyor; klangbruecke Windows 10'da LAF `Unavailable` iken bile kaydı alabildi. Burada ise kayıt sessizce reddediliyor. Bu makine Insider sürümünde olduğu için aynı davranışın kararlı Windows 11'de (24H2, 25H2) olup olmadığı **bilinmiyor**. Kesin cevap için ya kararlı bir Windows 11'de deneme ya da Microsoft'tan LAF token'ı gerekiyor.

Denenmeyen: Sefirah'ın Windows'tan çıkarılmış bir anahtarla LAF token'ı üretmesi. Microsoft'un erişim kontrolünü dolanmak olduğu için Fenpo'da kullanılmıyor (DECISIONS #6).

## Yeniden deneme (17 Ekim 2026, Windows 11 26H2 build 26300.9711, Insider kanalı yok, Galaxy S10+)

Bu makinenin Insider'da olmadığı görüldü (WindowsSelfHost kanalı boş): yukarıdaki "Insider" notu yanlış olabilir, bu Windows 11'in normal sürümü. iPhone yeniden eşleştirildikten sonra HFP taşıyıcısı olarak sadece Galaxy S10+ göründü; aynı paket onunla çalıştırıldı.

| Adım | Sonuç |
|---|---|
| `PhoneLineTransportDevice` | Galaxy S10+ (HFP Audio Gateway) bulundu |
| LAF `phonelinetransportdevice_v1` | **`Unavailable`** |
| `RequestAccessAsync` | `Allowed` |
| `RegisterApp` / `IsRegistered` | Hata yok, **false** |
| `ConnectAsync` | `False` |

(30 Aralık denemesi bu sonucu düzeltir, aşağıya bak.) Sonuç iPhone'dakiyle aynı: telefondan bağımsız olarak Windows, LAF token'ı olmayan uygulamanın HFP kaydını sessizce reddediyor. "Kararlı Windows'ta denemek" seçeneği bu makinede zaten denenmiş oldu. Geriye Microsoft'tan LAF erişimi istemek kalıyor.

## Üçüncü deneme (30 Aralık 2026, Windows 11 26H2 build 26300.10251, Sena'nın bilgisayarı, iPhone)

Aynı paket iki kez çalıştırıldı. Tek fark, ikincisinde bildirimdeki `uap13:Extension Category="windows.phoneCallActivation"` satırı.

| Adım | Eski bildirim | `phoneCallActivation` ile |
|---|---|---|
| `RequestAccessAsync` | `Allowed` | `Allowed` |
| `RegisterApp` / `IsRegistered` | **false** | **true** |
| `PhoneLine` | denenmedi | iPhone için hat **oluştu** (`TransportDeviceId` bizim, `canDial=False`) |
| `ConnectAsync` | denenmedi | `False` (2 ila 4 saniye arayla dört kez, `phoneCallSystem` yeteneğiyle de) |

Yukarıdaki "LAF token'ı olmayan uygulamanın kaydı sessizce reddediliyor" sonucu **yanlıştı**: kaydı engelleyen LAF değil, eksik bildirimdi. Bağlantının neden kurulmadığı bilinmiyor. iPhone o sırada mesaj ve rehber erişimini de reddediyordu (0xC3, 0xC1). Sıradaki deneme: iPhone'u iki taraftan kaldırıp bu bildirim kuruluyken yeniden eşleştirmek ve gerçek bir aramayla bakmak. Bu koşuldaki ses hiç denenmedi.

## Karar

- **Aşama 2'de aramalar yedek yolla yapılır:** gelen arama ANCS'nin `IncomingCall` bildiriminden Ada'da gösterilir. "Yanıtla" ANCS olumlu aksiyonu, "Reddet" olumsuz aksiyonu gönderir. Ses iPhone'da kalır; arama başlatma PC'den yapılamaz. ANCS aksiyonları S1'de çalıştı, `IncomingCall` kategorisi henüz cihazda görülmedi.
- HFP yolu kapanmadı, beklemeye alındı: (1) kararlı bir Windows 11'de aynı paketle deneme, (2) Microsoft'a LAF erişim talebi. İkisinden biri olumlu dönerse HFP Aşama 2'ye geri girer.
- Ürün mimarisi buna hazır kurulur: arama servisi `ICallSource` arayüzünün arkasında. İlk uygulaması ANCS, ileride HFP.

## Ürün koduna etkisi

1. `Fenpo.Core`'da arama için kaynaktan bağımsız bir arayüz: gelen arama olayı, yanıtla, reddet; "PC'den ses" ve "numara çevir" yetenek bayrağıyla.
2. Ada'daki gelen arama görünümünde "Bilgisayardan yanıtla" yerine "Yanıtla" (iPhone'da açılır) ve "Reddet" gösterilir. Tasarımdaki üç düğmeli ada (`iPhone'da yanıtla`, `Reddet`, `Yanıtla`) iki düğmeye iner; bu tasarım değişikliği Buğra'nın onayına gider.
3. Aramalar sayfasındaki tuş takımı ve "Ses bilgisayarın hoparlör ve mikrofonundan geçer" metni HFP gelene kadar gizlenir. Arama geçmişi PBAP'tan gelmeye devam eder.
4. MSIX paketi `phoneLineTransportManagement` yeteneğini şimdilik taşımaz; HFP dönerse eklenir. Böylece Store yolu da açık kalır (PLAN açık konular, dağıtım).
5. Paketli konsol + takma ad + gevşek kayıt düzeni hızlı deneme için işe yarıyor; S7 (sanal kamera) MSIX kaydı denemesinde de kullanılabilir.

## Açık kalanlar

- Aynı API ile çalışan hazır bir uygulamayla (Thy Phone veya Sefirah) bu makinede ayırt edici deneme.
- Kararlı Windows 11'de (24H2/25H2) aynı paketle `RegisterApp`.
- Microsoft'a LAF talebi (`com.microsoft.windows.applicationmodel.phonelinetransportdevice_v1`).
- ANCS `IncomingCall` bildirimi ve olumlu/olumsuz aksiyonların gerçek bir aramada denenmesi.
