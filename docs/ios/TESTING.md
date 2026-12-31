# iOS cihaz testleri

| Kilometre taşı | Kim, nerede | Bölüm |
|---|---|---|
| 1: S4 ve S6 | Ortak, kendi Mac'i ve iPhone'u; PC yerine Mac'teki test aracı | Aşağıda, 1–5 |
| 2: gerçek PC ile eşleşme | Buğra, Windows PC'si ve TestFlight'tan kurduğu iPhone | [Kilometre taşı 2](#kilometre-taşı-2-gerçek-pc-ile-eşleşme) |
| TestFlight'a yükleme | Ortak, Mac'te | [TestFlight](#testflight) |

# Kilometre taşı 1 (S4, S6)

Bu liste Mac'i ve iPhone'u olan ortak için. Windows uygulamasına gerek yok: PC'nin yerini Mac'te çalışan küçük bir araç (`FenpoTestPeripheral`) alıyor. Araç, Windows'un yapacağı gibi aynı Bluetooth servisini yayınlıyor, aynı şifrelemeyi ve parçalamayı kullanıyor.

İki soruya cevap arıyoruz (DECISIONS #14):

- **S4:** Fenpo arka plandayken, kilitliyken, zorla kapatıldıktan sonra ve Bluetooth kapatılıp açıldıktan sonra Bluetooth üzerinden uyanıyor ve mesaj alıyor mu?
- **S6:** PC'den gelen pano içeriği, uygulama arka plandayken iPhone'un panosuna yazılabiliyor mu?

Sonuçlar mimariyi değiştirebilir (RESEARCH §5, §6). Gördüğünüzü olduğu gibi yazın; "çalışmadı" da değerli bir sonuç.

## Gerekenler

| | |
|---|---|
| Mac | Apple silicon, macOS Tahoe 26.6 veya sonrası, Bluetooth açık |
| Xcode | 26.6 veya 27 (CI 26.6 ile derliyor) |
| iPhone | iOS 26 veya 27. Elinizde iOS 18 bir iPhone varsa T5–T7'yi onda da tekrarlayın: zorla kapatma sonrası geri gelme iOS 26 ile değişti |
| Hesap | Milvasoft Apple Developer ekibinde bir Apple hesabı (Team ID `2AAA8VGR55`) |
| Araçlar | `brew install xcodegen protobuf` |

iPhone'da **Ayarlar → Gizlilik ve Güvenlik → Geliştirici Modu** açık olmalı (Xcode'dan kurulan uygulamalar için).

## 1. Derleme ve kurulum

Buğra size test edilecek commit'i söyler. O commit'in CI'ı yeşil olmalı: <https://github.com/Milvasoft/fenpo/actions/workflows/ios.yml>.

```bash
git clone https://github.com/Milvasoft/fenpo.git
cd fenpo
git checkout <commit>
ios/scripts/generate-proto.sh
cd ios && xcodegen generate && open Fenpo.xcodeproj
```

1. Xcode'da üstteki şemadan **Fenpo**'yu ve kablolu iPhone'u seçin.
2. **Signing & Capabilities**'te ekip Milvasoft olmalı ("Automatically manage signing" açık). Uygulama kimlikleri (`com.fenpo.app`, `.share`, `.widgets`) ve App Group (`group.com.fenpo`) hesapta hazır.
3. **Product → Run** ile kurun. Uygulama açılınca Xcode'da **Stop**'a basın.
4. **Testlere başlamadan önce uygulamayı ana ekrandan kendiniz açın.** Xcode'un hata ayıklayıcısı bağlıyken iOS uygulamayı askıya almaz; arka plan testleri yanlış sonuç verir.

## 2. Mac'te test aracını çalıştırma

Ayrı bir Terminal penceresinde, reponun kökünde:

```bash
swift run --package-path ios/Tools/FenpoTestPeripheral 2>&1 | tee ~/fenpo-peripheral.log
```

- macOS Bluetooth izni sorarsa verin (Sistem Ayarları → Gizlilik ve Güvenlik → Bluetooth → Terminal).
- `Advertising Fenpo Test with the Fenpo service` satırını görmelisiniz.
- `help` komutları listeler. Pencereyi testler boyunca açık tutun; çıktı `~/fenpo-peripheral.log` dosyasına da yazılır.

## 3. Test eşleşmesi

1. iPhone'da Fenpo → **Ayarlar** → en alttaki **Fenpo 0.1.0 (…)** yazısına 7 kez dokunun. **Geliştirici** menüsü açılır; bundan sonra Ayarlar'da da görünür.
2. **Test Mac'iyle eşleş**'e dokunun. iOS'un aksesuar seçicisi açılır, **Fenpo Test**'i seçin.
3. iOS bir Bluetooth eşleşme isteği gösterir, onaylayın.
4. Beklenen sonuçlar:
   - Mac'te `Phone subscribed`, `← Hello`, `→ Hello`, `→ PcStatus` satırları görünür.
   - iPhone'da "Test Mac'iyle eşleşildi." yazar.
   - Geliştirici → Durum'da **Bluetooth** `ready`, **Bluetooth'taki PC** `Fenpo Test Mac` olur.

Mac ile iPhone aynı Apple hesabını kullanıyorsa eşleşme penceresi hiç çıkmayabilir. Çıkıp çıkmadığını not edin.

## 4. Testler

Her testte üç şeyi not edin: Mac'teki çıktı, iPhone'daki kayıt (Geliştirici → Kayıt) ve beklenenle aynı olup olmadığı. Kayıttaki `app background` ve `app active` ifadeleri, mesaj geldiğinde uygulamanın hangi durumda olduğunu gösterir. `Launch ..., reason: Bluetooth restoration` satırı, iOS'un uygulamayı Bluetooth yüzünden yeniden başlattığı anlamına gelir.

### S4: arka planda Bluetooth

| # | Adım | Beklenen |
|---|---|---|
| T1 | Fenpo açıkken Mac'te `ping` | Mac'te 1 saniye içinde `← Pong`; iPhone kaydında `Received Ping ..., app active` |
| T2 | Fenpo'yu ana ekrana alın (kapatmadan), 1 dakika bekleyin, `ping` | `← Pong`; kayıtta `app background` |
| T3 | iPhone'u kilitleyin, 5 dakika bekleyin, `ping` | `← Pong`; kayıtta `app background` |
| T4 | Kilitli iPhone'u 30 dakika bırakın, sonra `ping` | `← Pong`. Kayıtta araya bir `Launch ..., reason: Bluetooth restoration` girdiyse iOS uygulamayı bellekten atıp Bluetooth için yeniden başlatmış demektir. Not edin |
| T5 | Uygulama değiştiriciden Fenpo'yu yukarı kaydırarak **zorla kapatın**. 1 dakika bekleyin, `ping` (gerekirse birkaç kez) | iOS 26+ ve AccessorySetupKit ile: Mac'te `← Pong`, kayıtta `reason: Bluetooth restoration`. Pong gelmezse: Mac'te Ctrl-C ile aracı kapatıp yeniden açın, 1 dakika bekleyin, tekrar `ping` |
| T6 | Denetim Merkezi'nden Bluetooth'u kapatın, 10 saniye bekleyin, açın. Fenpo'yu açmadan `ping` | Mac'te yeniden `Phone subscribed`, sonra `← Pong` |
| T7 | Aynısını **Ayarlar → Bluetooth** anahtarıyla yapın | TN3115'e göre burada uygulama geri gelmeyebilir. Ne olduğunu yazın |
| T8 | Mac'te aracı Ctrl-C ile kapatın, 2 dakika sonra yeniden çalıştırın. Fenpo'yu açmayın | 1–2 dakika içinde Mac'te kendiliğinden `Phone subscribed` ve `← Hello` |
| T9 | iPhone'u yeniden başlatın, kilidi bir kez açın, Fenpo'yu açmayın. `ping` | `← Pong`; kayıtta `reason: Bluetooth restoration` |
| T10 | iPhone kilitliyken Mac'te `ping-every 60`, 30 dakika bekleyin, `stop` | Kaç Ping'e Pong geldiğini sayın (Mac çıktısında `← Pong` satırları) |
| T10b | Fenpo telefonda açık ve Bluetooth ile bağlıyken PC'deki Fenpo'yu kapatıp yeniden açın; telefonda Fenpo'yu öne getirin, 20 saniye bekleyin, sonra telefonu kilitleyin | PC'de telefon bağlı kalır. PC kaydında yeniden `Fenpo BLE channel opened by`, telefon kaydında gerekirse `Opening the Fenpo channel again` yazar. Denenmedi |

### S6: arka planda pano

Panoyu kontrol etmek için Notlar'da yeni bir not açıp yapıştırın.

| # | Adım | Beklenen |
|---|---|---|
| T11 | Fenpo açıkken `clip Merhaba ön plan` | Notlar'a "Merhaba ön plan" yapışır; kayıtta `Clipboard from PC: text ..., app active, changeCount n -> n+1` |
| T12 | `clip-in 20 Merhaba arka plan`, hemen Fenpo'dan çıkıp Notlar'ı açın, 25 saniye bekleyip yapıştırın | Asıl soru bu: yapışan metin "Merhaba arka plan" mı? Kayıttaki `app background` satırında `changeCount` arttı mı? |
| T13 | `clip-in 20 Merhaba kilit`, iPhone'u kilitleyin, 30 saniye sonra kilidi açın, Notlar'a yapıştırın | Aynı soru, kilitliyken |
| T14 | T5'te zorla kapatılan uygulama geri geldiyse: Fenpo'yu zorla kapatın, `clip Merhaba kapalı`, 1 dakika sonra yapıştırın | Yapışan metni ve kayıttaki `Launch` satırını yazın |

### Pano kısayolları (Aşama 3'ün erken denemesi, isteğe bağlı)

Önce Denetim Merkezi'ni düzenleyip **Kontrol Ekle**'den Fenpo'nun üç düğmesini ekleyin: Panoyu gönder, PC'den yapıştır, PC'yi kilitle. Her testten sonra iPhone kaydındaki `... runs in the app process` ya da `... runs in the widget extension process` satırını not edin. Düğmenin işi hangi süreçte yaptığı henüz bilinmiyor, bu testlerin asıl sorusu bu.

| # | Adım | Beklenen |
|---|---|---|
| T15 | Notlar'da bir kelime kopyalayın, Denetim Merkezi'nden **Panoyu gönder** | Fenpo kısa bir an açılır; Mac'te `clipboard from phone: "..."` |
| T16 | Mac'te `pc-clip Merhaba PC`, iPhone'da Denetim Merkezi'nden **PC'den yapıştır**, sonra Notlar'a yapıştırın | "Merhaba PC" yapışır. Fenpo açık değilken ve kilit ekranından da deneyin |
| T17 | Denetim Merkezi'nden **PC'yi kilitle** | Mac'te `the phone asked to lock the PC` |
| T18 | Kısayollar'da yeni bir kısayol yapın: **Panoyu Al** → Fenpo **Metni PC'ye gönder**. Ayarlar → Erişilebilirlik → Dokunma → Arkaya Dokun'a bağlayın. Başka bir uygulamada bir şey kopyalayıp telefonun arkasına iki kez dokunun | Fenpo açılmadan Mac'te `clipboard from phone` |

### Telefonu çaldır, kilit ekranı widget'ları, PC'de aç (isteğe bağlı)

Test eşleşmesinden sonra Fenpo öne geldiğinde bildirim izni sorulur; izin verin.

| # | Adım | Beklenen |
|---|---|---|
| T19 | Fenpo açıkken Mac'te `ring` | "Fenpo çalıyor" ekranı ve ses; sessiz anahtar açıkken bile çalar. **Durdur** sesi keser. Bir kez de Mac'ten `ring-stop` ile durdurun |
| T20 | Fenpo arka plandayken ve iPhone kilitliyken `ring` | Sesli bir bildirim gelir. Sessiz modda ses beklenmez (iOS kısıtı). Bildirime dokununca Fenpo açılır ve ses durur |
| T21 | Kilit ekranını düzenleyip Fenpo'nun **PC durumu**, **PC pili** ve **PC'den yapıştır** widget'larını ekleyin. Mac'te `battery 64` | PC pili halkası %64'ü gösterir, PC durumu "Fenpo Test · Bağlı" der. Mac'te aracı kapatınca birkaç saniye içinde "Bağlı değil" olur. Yapıştır widget'ı T16'daki gibi çalışır |
| T22 | Kısayollar'da yeni kısayol: **Paylaşım Sayfasında Göster** (girdi: URL) → Fenpo **PC'de aç**. Safari'de bir sayfayı bu kısayolla paylaşın | Mac'te `open on PC: https://...` |

Paylaşım menüsündeki Fenpo uzantısının **PC'de aç** düğmesi Wi‑Fi kanalını kullanır. Windows'ta Wi‑Fi eşleşmesi gelince kilometre taşı 2'de denenecek.

## 5. Geri bildirim

Buğra'ya şunları gönderin:

1. Commit (`git rev-parse --short HEAD`), Xcode sürümü, iPhone modeli ve iOS sürümü.
2. Aşağıdaki tabloyu doldurun:

   | Test | Sonuç (✓/✗/kısmen) | Not |
   |---|---|---|
   | T1 | | |
   | … | | |
   | T22 | | |

3. Uygulama kaydı: Geliştirici → Kayıt → **Dışa aktar** (Mac'e gönderin, `fenpo-log.txt`).
4. Mac aracının kaydı: `~/fenpo-peripheral.log`.
5. Eşleşme penceresi çıktı mı, aksesuar seçicide "Fenpo Test" nasıl göründü (ekran görüntüsü yeter).

## Sorun giderme

| Belirti | Ne yapmalı |
|---|---|
| Seçicide "Fenpo Test" yok | Mac'te `status` yazın: Bluetooth `5` olmalı ve `Advertising` satırı görünmüş olmalı. Terminal'in Bluetooth iznini kontrol edin |
| Mac'te `Dropped message: replayed` ya da iPhone kaydında `replayed` | Sayaçlar uyuşmuyor. iPhone'da Geliştirici → **Eşleşmeyi ve kimliği sil**, Mac'te `~/Library/Application Support/FenpoTestPeripheral/counters.json` dosyasını silin, 3. adımı tekrarlayın. Bu dosyayı iPhone'daki eşleşmeyi sıfırlamadan silmeyin |
| `Not sent: the phone is not subscribed` | Bağlantı yok. iPhone'da Geliştirici → Durum'daki Bluetooth değerine bakın; `connecting` ise birkaç saniye bekleyin |
| Xcode imzalama hatası | Xcode → Settings → Accounts'ta Milvasoft ekibi görünmeli; iPhone kabloyla bağlı ve güvenilir olmalı |

## Notlar

- Test aracının şifreleme anahtarı sabit ve herkese açık (`TestPeripheral.bleChannelKey`). Sadece Geliştirici menüsündeki test eşleşmesinde kullanılır; gerçek bir PC için hiçbir zaman kullanılmaz.
- Kayıtta pano içeriği yer almaz, sadece türü ve uzunluğu yazılır.
- Gerçek Windows uygulamasıyla uçtan uca eşleşme (QR → Wi‑Fi → Bluetooth) kilometre taşı 2'de denenecek.

# Kilometre taşı 2: gerçek PC ile eşleşme

Buğra'nın Windows PC'si ve iPhone'u ile, QR → Wi‑Fi → Bluetooth eşleşmesinin uçtan uca denenmesi (DECISIONS #14, #15). Windows tarafının eşleşmesi ve kontrol kanalı `main`'de (468655e), BLE kanalı da öyle (f65f0e9).

## Hazırlık

- **Windows:** `main`'deki son Fenpo derlemesi açık. Phone Link kapalı (Bluetooth bağlantısını tutuyor). PC ile iPhone aynı Wi‑Fi ağında. Windows güvenlik duvarı ilk açılışta Fenpo için izin sorarsa **Özel ağlar**'a izin verin.
- **iPhone:** Fenpo'yu TestFlight'tan kurun (aşağıdaki TestFlight bölümü). Daha önce Mac'le test eşleşmesi yapıldıysa önce Geliştirici → **Eşleşmeyi ve kimliği sil**.
- iPhone, Windows Ayarlar'dan zaten Bluetooth ile eşleşmişse (Aşama 1'in uygulamasız eşleşmesi, DECISIONS #28), M2'de iOS'un eşleşme penceresi çıkmayabilir. Bunu not edin.

## Testler

| # | Adım | Beklenen |
|---|---|---|
| M1 | Windows'ta **iPhone'unu bağla** ekranını açın. iPhone'da Fenpo → **Kodu okut** ile QR'ı okutun | Tarayıcı açılınca iOS yerel ağ izni sorar; **İzin Ver**. "Neredeyse bitti" ekranında **Wi‑Fi bağlantısı** işaretlenir: "<PC> ile şifreli kanal kuruldu" |
| M2 | **Bluetooth'u bağla** | Aksesuar seçicisi açılır. PC hangi adla görünüyor (QR'daki ad mı, Bluetooth adı mı)? Seçin; iOS eşleşme isteği gelir, onaylayın |
| M3 | iOS "Bildirimlerini paylaşmak istiyor" diye sorar; **İzin Ver** | **Bildirim paylaşımı** adımı işaretlenir (PC'den `PcStatus`); **Bitti** düğmesi çıkar |
| M4 | **Bitti** | Ana ekranda PC kartı: ad ve yeşil Bluetooth. Geliştirici → Durum: Bluetooth `ready`, Bluetooth'taki PC adı ve özellikler dolu |
| M5 | Windows'ta telefon satırına bakın | iOS sürümü ve model (Hello'daki `os_version`, `model`) doğru |
| M6 | Başka bir telefondan bu iPhone'a mesaj gönderin | Windows'ta bildirim görünür (ANCS, aynı Bluetooth bağı) |
| M7 | Windows'ta Fenpo'yu kapatıp açın; iPhone'da Fenpo'yu açmayın | 1 dakika içinde yeniden bağlanır: Windows'ta telefon bağlı görünür, iPhone kaydında `Received Hello` |
| M8 | PC'yi yeniden başlatın | M7 ile aynı |
| M8b | iPhone'da Fenpo arka plandayken Windows'ta yalnızca Fenpo'yu yeniden başlatın (ya da PC'nin Bluetooth'unu kapatıp açın) | Birkaç saniye içinde Windows kaydında "Fenpo BLE channel opened"; iPhone kaydında `Fenpo service changed on the PC; rediscovering` (ya da `Fenpo service missing; trying again`), `Subscribed to tx; sending Hello` |
| M9 | Tarayıcıyı tekrar açıp 10 saniye bekleyin, kapatın. Geliştirici → Kayıt | `[Bonjour] Found ...` satırında PC'nin `_fenpo._tcp` kaydı ve TXT'deki `id`, `v`. Windows tarafı bunun telefonda doğrulanmasını istedi |
| M10 | iPhone hücresel veride, Wi‑Fi kapalıyken QR okutun | Birkaç saniyede "iPhone Wi‑Fi’a bağlı değil". Wi‑Fi'ı açıp **Yeniden dene**: aynı kodla devam eder |
| M11 | QR'ın fotoğrafını çekin, 6 dakika bekleyin (QR 5 dakikada yenilenir), fotoğraftaki eski QR'ı okutun | "Bu kod artık geçmiyor" ve **Kodu yeniden okut** |
| M11b | Yakında Fenpo'su açık **ikinci bir PC** varken (ör. Buğra'nın ve Sena'nın PC'leri) eşleştirin; M2'de seçiciden bilerek yanlış PC'yi seçin | Seçici bütün Fenpo PC'lerini gösterebilir. Yanlış PC seçilince iOS eşleşme sormaz, "Bu doğru bilgisayar mı?" çıkar; kayıtta `Left the Bluetooth link: Bluetooth name … does not fit the paired PC`. **Başka bilgisayar seç** seçiciyi yeniden açar, doğru PC ile adım tamamlanır |
| M11c | M11b'de soru çıkınca **Kapat**'a basın | Ana ekranda "Bluetooth doğru bilgisayara bağlı değil"; başka PC için eşleşme isteği gelmez, Wi‑Fi çalışır. **Bilgisayarı seç** aynı soruyu açar |
| M11d | iPhone önceden A bilgisayarıyla eşleşikken, A açık ve yakındayken B'nin kodunu okutun, seçicide B'yi seçin | PC sekmesinde etkin bilgisayar B; B'de telefon bağlı görünür. Kayıtta `BLE Hello from` B'den gelir. A yanıtladıysa ya da 20 saniye yanıt gelmediyse "Bu doğru bilgisayar mı?" çıkar (`Left the Bluetooth link`), adım tamamlanmaz |
| M12 | PC sekmesi → **Eşleştirmeyi kaldır** | Ana ekran "Bilgisayarını ekle"ye döner; aksesuar iOS Ayarlar → Gizlilik ve Güvenlik → Aksesuarlar'dan da kalkar |

## Eşleşme ve bağlantı onarımı

Hepsi açık: bu satırların hiçbiri henüz cihazda denenmedi. Olmayan satır için iPhone kaydını (Geliştirici → Kayıt) gönderin.

| # | Adım | Beklenen |
|---|---|---|
| K1 | Fenpo'yu silip yeniden kurun, kodu okutun, yerel ağ sorusunu 20 saniye açık bırakıp **İzin Ver** | "Yerel ağ izni bekleniyor"; izinden sonra kodu yeniden okutmadan devam eder |
| K2 | K1'i **İzin Verme** ile yapın | Yaklaşık bir dakika içinde "Yerel ağ izni kapalı" ve **Ayarlar’ı aç**. İzni açıp dönünce **Yeniden dene** aynı kodla çalışır |
| K3 | PC'de birden çok ağ kartı varken (VPN, sanal makine, Ethernet) kodu okutun | PC'deki soru birkaç saniyede, bir kez çıkar |
| K4 | PC'deki soruyu reddedin; ayrı bir denemede hiç yanıtlamayın | "Bilgisayar eşleşmeyi onaylamadı"; ikincisinde en geç 90 saniyede "Bilgisayardan yanıt gelmedi". Kamera, PC'de hâlâ görünen kullanılmış kodu kendiliğinden yeniden almaz |
| K5 | Tarayıcıya başka bir QR (ör. Wi‑Fi kodu) gösterin | "Bu bir Fenpo kodu değil"; kamera açık kalır, ardından doğru kod okunur |
| K6 | Her adımda **Kapat** ve **Kodu yeniden okut**'u deneyin | Hiçbir adımda takılmaz; PC onayladıysa eşleşme kalır |
| K7 | Bluetooth adımında **Sonra yap** | "Bağlandı"; ana ekranda "Bluetooth daha kurulmadı", düğmesi yalnızca Bluetooth adımını açar |
| K8 | Bluetooth adımında seçiciyi kapatın; ayrıca iPhone'da Bluetooth kapalıyken deneyin | Nedeni söyleyen metin ve **Yeniden dene**; ikinci deneme çalışır |
| K9 | Windows'ta PC'nin adını değiştirip yeniden başlatın, sonra eşleştirin; ad farklı görünüyorsa **Bu benim bilgisayarım** | Adım tamamlanır, soru sonraki açılışlarda bir daha çıkmaz |
| K10 | En büyük yazı boyutu, VoiceOver, açık ve koyu temayla eşleşme ekranlarını ve ana ekrandaki uyarıları gezin | Metin kesilmez, düğmelere ulaşılır; hata çıkınca VoiceOver okur |
| W1 | Fenpo öndeyken yönlendiriciyi ya da iPhone'un Wi‑Fi'ını kapatıp açın | Fenpo'yu kapatmadan, ağ geldikten sonra 20 saniye içinde Wi‑Fi yeniden bağlanır |
| W2 | Fenpo öndeyken PC'yi uykuya alın, 2 dakika sonra uyandırın | Yaklaşık 35 saniyede Wi‑Fi bağlı görünmez (`no answer from the PC`); uyanınca kendiliğinden bağlanır |
| W3 | PC'nin IP adresini değiştirin (başka ağ ya da DHCP), Fenpo'yu açın | Bonjour ile bulur ve bağlanır; sonraki açılışta yeni adres de bilinir |
| W4 | PC'deki Fenpo'da bu iPhone'u kaldırın, iPhone'da Fenpo'yu açın | "Bilgisayarın bu iPhone’u tanımıyor" ve **Kodu okut**; denemeler durur |
| W5 | Büyük bir dosya aktarırken ve 10 dakika boş beklerken bağlantıyı izleyin | Bağlantı kendi kendine kopmaz |
| W6 | Fenpo'yu 30 dakika açık tutun: PC açık, sonra PC kapalı | Pil ve ısınma kabul edilebilir mi? |
| B1 | Windows Ayarlar'da iPhone'u Bluetooth aygıtlarından kaldırın, iPhone'da Fenpo'yu açın | "Bluetooth eşleşmesi artık çalışmıyor"; eşleşme isteği tekrar tekrar çıkmaz. Metindeki adımlarla ve **Bluetooth’u bağla** ile düzelir |
| B2 | iPhone'da Ayarlar → Bluetooth → PC → **Bu Aygıtı Unut** | Ana ekran ne yapılacağını söyler; **Bluetooth’u bağla** ile düzelir |
| B3 | Aynı PC ile, eşleştirmeyi kaldırmadan yeniden kod okutun | Bluetooth yeni anahtarla kendiliğinden bağlanır; pano ve bildirimler iki yönde çalışır |
| B4 | PC'yi menzilden çıkarıp geri getirin, uçak modunu açıp kapatın, 10 kez | Her seferinde yeniden bağlanır; "Bluetooth eşleşmesi artık çalışmıyor" hiç çıkmaz |
| L1 | iPhone eşleşmiş ve PC yakındayken iPhone'u yeniden başlatın, 5 dakika kilidi açmadan bekleyin, sonra açın | Eşleşme durur. Fenpo'yu açmadan bir dakika içinde Bluetooth bağlanır. Kayıtta `First launch: keychain leftovers removed` **olmaz** |
| L2 | L1'den sonra widget'lara ve Dosyalar'daki PC konumuna bakın | İkisi de PC'yi göstermeyi sürdürür |
| L3 | Fenpo'yu silin, yeniden kurun, açın | "Bilgisayarını ekle"; kayıtta `First launch: keychain leftovers removed` ve `First launch recorded`; yeni eşleşme çalışır |
| L4 | App Store'daki sürümden bu derlemeye, eşleşmeyi kaldırmadan güncelleyin | Yeniden eşleşme gerekmez; Bluetooth ve Wi‑Fi bağlanır |

## Gerçek PC ile özellikler

Windows tarafı bunların hepsini sunuyor (pano, `ClipboardRequest`, `LockPc`, `RingDevice`, `OpenUrl`, `DeviceState` ve odak, dosya aktarımı, Kamera sayfasındaki önizleme, fare, klavye ve sunum kumandası). M1–M4 bittikten sonra, iPhone ile PC aynı Wi‑Fi'dayken:

| # | Adım | Beklenen |
|---|---|---|
| F1 | Fenpo'yu açın, Geliştirici → Durum | **Wi‑Fi kanalı** `connected`, **PC adresleri** dolu (PC'nin `DeviceState.addresses`'i) |
| F2 | Bir metin kopyalayın, ana ekranda **Panoyu gönder** | PC'de yapıştırınca aynı metin. Kısa metin Bluetooth'tan gider (kayıtta `over BLE`) |
| F3 | 5 KB'tan uzun bir metinle F2 | Kayıtta `Too large for BLE, using Wi-Fi`, PC'de metin tam |
| F4 | PC'de bir şey kopyalayın, iPhone'da **PC'den yapıştır** | iPhone panosunda aynı metin |
| F5 | Denetim Merkezi'ne Fenpo düğmelerini ekleyip **PC'yi kilitle** | Windows kilitlenir. Fenpo kapalıyken de dene; olmazsa kayıttaki süreç adını yazın |
| F6 | Safari'de bir sayfayı Paylaş → Fenpo → **PC'de aç** | Sayfa PC'nin tarayıcısında açılır |
| F7 | Windows'tan **Telefonu çaldır**, iPhone kilitliyken | Bildirim ve ses; Fenpo'yu açınca çalma ekranı, **Durdur** |
| F8 | Fenpo → Aktarımlar → **+**, 3 fotoğraf seçin | Aktarımlar'da "Sürüyor" satırı ilerler; PC'nin indirme klasöründe 3 dosya; satır "Biten"e geçer |
| F9 | Fotoğraflar'da 200 MB'tan büyük bir video → Paylaş → Fenpo → **1 dosyayı PC'ye gönder** | Paylaşım sayfasında ilerleme; PC'de video tam, boyutu aynı |
| F10 | F8'i büyük bir videoyla (10 MB üstü) tekrarlayın, gönderim sürerken iPhone'u kilitleyin | Kilit ekranında Canlı Etkinlik: "PC’ye gönderiliyor", yüzde ve çubuk; Dinamik Ada'lı telefonda adada yüzde. Aktarım bitince kaybolur |
| F11 | F10 sürerken Fenpo'dan başka uygulamaya geçin, 1 dakika bekleyin | Aktarım sürer ve biter (arka plan süresi). Bitmezse kayıttaki son satırları yazın |
| F12 | Windows'tan iPhone'a 2 dosya gönderin | iPhone'da "Bilgisayardan dosya geldi" bildirimi; Dosyalar → iPhone'umda → Fenpo içinde iki dosya; Aktarımlar'da satırlar, dokununca önizleme |
| F13 | Aynı adla bir dosyayı ikinci kez gönderin | İkincisi "ad (2).uzantı" olarak kaydedilir, ilki silinmez |
| F14 | Aktarım sürerken PC'de iptal edin | iPhone'da satır "İptal edildi" ya da "Tamamlanmadı"; yarım dosya Fenpo klasöründe kalmaz |
| F14b | Fenpo arka planda (kapatmadan başka uygulamaya geç), Windows'tan bir dosya ve bir resimli pano öğesi gönder | Kayıtta `Wi-Fi wanted by PC for …`, sonra `Wi-Fi channel open for the PC`; dosya Dosyalar › Fenpo'ya, resim panoya gelir. 30 sn sonra `Wi-Fi channel idle; closing it` |
| F15 | iPhone'da Fenpo açıkken Windows'ta Fenpo → **Kamera** sayfasında önizlemeyi başlatın (PC 1920×1080, 30 fps, 6 Mbps, H.264, sessiz ister) | iPhone'da kamera ekranı açılır, PC'de görüntü gelir. Gecikme yaklaşık kaç saniye? Diğer uygulamalar için web kamerası aygıtı PC'de henüz yok |
| F16 | Kamera açıkken 0,5 / 1× / 2, **Çevir**; Ortala ve Mikrofon düğmeleri yok (18 Ekim'de kaldırıldı) | PC'deki görüntü değişir; görüntü yan yatmıyor mu? |
| F17 | Fenpo arka plandayken F15 | iPhone'da "Bilgisayarın kamerayı kullanmak istiyor" bildirimi; dokununca kamera başlar |
| F18 | Kamera açıkken **Ekranı karart**, 5 dakika bekleyin | Görüntü sürer; telefon ne kadar ısındı, pil ne kadar düştü? |
| F19 | Kamerayı iPhone'da **Kamerayı kapat** ile, sonra PC'deki önizlemeyi kapatarak durdurun | İki yolda da kamera kapanır, PC'de görüntü donmuş kalmaz |
| F20 | Windows'ta **Odak modunu eşitle** açık. iOS Ayarlar → Odak → Rahatsız Etme → Filtre ekle → Fenpo, **PC’de sustur** açık. Rahatsız Etme'yi açıp kapatın | PC'de Fenpo bildirimleri odak açıkken susar (Bildirimler sayfasında yine listelenir, gelen aramalar Ada'da görünür), kapanınca döner |
| F21 | Fenpo Ayarlar → **Odak modunu eşitle** kapalıyken F20 | PC susmaz |
| F22 | Rahatsız Etme açıkken iPhone'da Fenpo'yu uygulama değiştiriciden kapatın, sonra yeniden açın | Bağlantı kopunca PC susmayı bırakır; Fenpo yeniden bağlanınca (Hello) odak durumu tekrar gönderilir ve PC yine susar. Kayıtta `Sent Focus state` |

| F23 | Kamera açıkken telefonu dik, yatay sola ve yatay sağa çevirin | PC'deki görüntü her durumda düz; dikte üstü ve altı kırpılmış 16:9 resim, boyut değişmez |
| F24 | Kamera açıkken iPhone'da sol üstteki **X** | Kamera iPhone'da hemen kapanır, PC "durdu" gösterir; kayıtta `Camera stopped: close button`. PC kamerayı kendiliğinden yeniden açıyorsa bunu yazın |
| R1 | PC sekmesi → **Fare ve klavye**. Tek parmakla kaydırın, dokunun | İmleç akıcı oynar, dokunuş sol tık |
| R2 | İki parmakla yukarı aşağı kaydırın; iki parmakla dokunun | Sayfa kayar (yön Windows dokunmatik yüzeyi gibi mi?); iki parmak dokunuşu sağ tık menüsünü açar |
| R3 | Bir pencere başlığında basılı tutun (titreşim), sonra parmağı oynatın, bırakın | Pencere sürüklenir, bırakınca bırakılır |
| R4 | **PC’ye yaz** alanına Türkçe karakterli bir cümle yazın, bir harf silin, Return | PC'de aynı metin (ş, ğ, ı doğru), silme ve Enter işler |
| R5 | Esc, Tab, oklar, Sil, Enter, **Başlat** tuşları | Her biri PC'de aynı tuşu basar; Başlat menüsü açılır |
| R6 | PowerPoint'te sunum açık: **Sunum kumandası** → **Başlat**, **Sonraki**, **Önceki**, **Siyah ekran**, **Bitir** | Slayt gösterisi başlar, ilerler, geri gider, ekran kararır, gösteri biter |
| R7 | Lazer alanında basılı tutup gezdirin, bırakın | PC ekranında nokta parmağı izler, bırakınca kaybolur |
| R8 | **PC’nin ekranını açık tut** açık, PC'nin ekran kapanma süresinden uzun bekleyin; sonra kumandadan çıkın | Açıkken ekran kapanmaz; çıkınca normale döner |
| R9 | Kısayollar'da **Sonraki slayt** eylemini Eylem Düğmesi'ne atayın, Fenpo kapalıyken basın | Sonraki slayta geçer; olmazsa kayıttaki `[Intents]` satırını yazın |
| R10 | Wi‑Fi kapalı, sadece Bluetooth ile R1 ve R6 | Çalışır, imleç biraz daha seyrek güncellenir |

| N1 | Windows'ta Fenpo'da bildirimlerini paylaşacağın bir uygulama seç (ör. Outlook), PC'de bir bildirim gelsin; iPhone kilitli ve Fenpo kapalıyken de dene | iPhone'da aynı başlık ve metinle bildirim; PC'de kapatınca iPhone'dan da kalkar. Wi‑Fi varken uygulama simgesi görünür |
| N2 | Fenpo Ayarlar → **PC bildirimleri** kapalıyken N1 | iPhone'da bildirim çıkmaz |
| N3 | iOS Ayarlar → Bluetooth → PC ⓘ → **Sistem Bildirimlerini Paylaş** kapalı | Fenpo ana ekranında "PC, iPhone’un bildirimlerini almıyor" kartı ve nasıl açılacağı; açınca kart kalkar |
| H1 | Fenpo Ayarlar → **Kişisel Erişim Noktası**: ad ve parolayı yaz, **Kaydet** | Windows'ta erişim noktası bilgisi görünür (PC `HotspotInfo` aldı) |
| H2 | Windows'ta **Erişim noktasına bağlan** | iPhone'da "Bilgisayarın erişim noktana katılmak istiyor" bildirimi; Kişisel Erişim Noktası'nı açınca PC bir dakika içinde katılır |
| H3 | **Kaldır**, sonra H2 | PC "ayarlanmadı" der |
| P1 | Windows'ta telefonun fotoğraflarına göz at (Wi‑Fi) | En yeniler önce, küçük resimler gelir; aşağı kaydırınca sonraki sayfa. İzin hiç sorulmadıysa Fenpo Ayarlar → İzinler → **Fotoğraflar** ile izin ver |
| P2 | PC'de birkaç fotoğraf ve bir video seç, indir | PC sormadan alır; HEIC ve MOV olduğu gibi gelir |
| P3 | iOS Ayarlar → Fenpo → Fotoğraflar **Sınırlı** | PC sınırlı erişimi gösterir, sadece seçilenler listelenir |
| S1 | Fenpo Ayarlar → **Ekran görüntülerini gönder** açık; başka uygulamada ekran görüntüsü al, Fenpo'ya dön | Görüntü PC'ye gider, Aktarımlar'da görünür; aynı görüntü ikinci kez gitmez |
| D1 | Windows'ta Fenpo'da bir klasör paylaş. iPhone'da Dosyalar → Göz At → Konumlar | PC'nin adıyla bir konum; içinde paylaşılan klasör |
| D2 | Bir belgeyi aç; bir resmin küçük resmine bak | Belge iner ve açılır; küçük resimler PC'den gelir |
| D3 | Dosyalar'da bir dosyayı PC klasörüne kopyala; bir dosyanın adını değiştir; bir klasör oluştur; bir dosyayı sil | Hepsi PC'de olur (silinen Geri Dönüşüm Kutusu'nda); aynı ad varsa " (2)" eklenir |
| D4 | PC'de klasöre dosya ekle, iPhone'da klasör açıkken bekle | Birkaç saniye içinde Dosyalar'da görünür (`FolderChanged`) |
| D5 | Eşleştirmeyi kaldır | Dosyalar'daki konum kalkar |
| E1 | PC sekmesi → **Ekranı PC’de göster** → **Yayını Başlat** | PC'de iPhone ekranı görünür (dik), 30 fps civarı; kontrol yok |
| E2 | Denetim Merkezi → Ekran Kaydı'na basılı tut → Fenpo → Yayını Başlat | E1 ile aynı |
| E3 | Windows'tan ekran yansıtmayı başlat (Fenpo kapalıyken de) | iPhone'da "Bilgisayarın ekranını göstermek istiyor" bildirimi; PC "onay bekleniyor" gösterir |
| E4 | Yansıtma sürerken PC'den durdur; iPhone'da kırmızı durum çubuğundan durdur | İkisinde de yayın biter; PC'den durdurunca iPhone "Bilgisayar ekranı göstermeyi durdurdu" der |
| E5 | 10 dakika yansıt | Yayın kendi kendine kesilmez (uzantı bellek sınırı) |

Kayıtta aranacaklar: `[Transfer]`, `[Camera]`, `[LiveActivity]`, `[Actions]`, `[Intents]`, `[Input]`, `[PcNotifications]`, `[Hotspot]`, `[Photos]`, `[Screenshots]`, `[Files]`, `[Screen]`. Uzantılar (Dosyalar, ekran yayını) da aynı kayda yazar. Uygulama ya da bir uzantı çökerse iOS Ayarlar → Gizlilik ve Güvenlik → Analiz ve İyileştirmeler → Analiz Verileri'nden `Fenpo` ile başlayan raporu gönderin.

Geri bildirim kilometre taşı 1'deki gibi: tablo, iPhone kaydı (Geliştirici → Kayıt → Dışa aktar) ve Windows'un kaydı.

## Yeni özellikler, Aralık 2026

Hepsi açık: bu satırların hiçbiri henüz cihazda denenmedi. Kod Mac'te derlenmeden yazıldı; önce CI yeşil olmalı. Windows'un da bu özellikleri taşıyan sürümü gerekir; hangi satırda eskisiyle deneneceği ayrıca yazıyor.

**G111'den sonrası için Mac derlemesinde bakılacaklar:** Bu bölüm Windows'ta yalnız sözdizimi denetiminden geçti; tür denetimi ilk kez Mac'te yapılır. `xcodegen generate`'ten sonra `FenpoShare` hedefinde `PageInfo.js` **Copy Bundle Resources**'ta olmalı, **Compile Sources**'ta olmamalı. En çok değişen dosyalar: `WiFiChannel.swift`, `CameraService.swift`, `H264Encoder.swift`, `ThrowPhotosView.swift`, `LatestPhotos.swift`. `ios/scripts/screenshots.sh` yeni `throw-photos` ekranını da çeker.

| # | Adım | Beklenen |
|---|---|---|
| G1 | iPhone'dan 500 MB'tan büyük bir video gönderirken yönlendiricinin Wi‑Fi'ını 1 dakika kapatıp açın | Aktarımlar'da "Bağlantı koptu…"; bağlantı gelince kaldığı yerden sürer (kayıtta `Going on at … bytes`), PC'de dosya tam ve açılır |
| G2 | G1'i PC'den iPhone'a giden bir dosyayla yapın | Aynı; dosya Fenpo klasöründe ancak tamamlanınca görünür |
| G3 | G2'de bağlantı kopukken Fenpo'yu uygulama değiştiriciden kapatıp yeniden açın | PC yeniden önerince kaldığı yerden sürer |
| G4 | Aktarım sürerken ve bağlantı kopukken satırdaki **X** | İki yanda da "İptal edildi"; PC'de yarım dosya kalmaz |
| G5 | Paylaş → Fenpo ile büyük bir video gönderirken Wi‑Fi'ı 30 saniye kapatın, sayfayı açık tutun | "Bağlantı koptu. Burayı açık tut…"; sonra kendiliğinden tamamlanır |
| G6 | G1'i Microsoft Store'daki (eski) Windows sürümüyle yapın | Baştan başlayarak tamamlanır ya da "Tamamlanmadı" der; PC'de bozuk dosya kalmaz |
| G7 | Eşleşmemiş iPhone'da Fenpo'yu açın; **Bağlantıyı bilgisayarına gönder**'i deneyin | Tek cümlelik tanıtım, **Bilgisayarımı bağla** ve Windows'a nereden kurulacağı; paylaşılan bağlantı Microsoft Store sayfasını açar |
| G8 | Eşleştirmeyi bitirin (bir kez Bluetooth ile, bir kez **Sonra yap** ile), **Bağlantıyı dene**'ye dokunun | "Şimdi çalışanlar" ve kalan varsa "Henüz değil"; deneme hangi yoldan yanıt geldiğini söyler; ekran **Bitti**'ye kadar kapanmaz |
| G9 | PC'yi kapatıp Fenpo'yu açın; sonra iPhone'da Wi‑Fi'ı, sonra Bluetooth'u da Ayarlar'dan kapatın | Önce "Bilgisayarın aranıyor", 5–10 saniye sonra sırayla "yanıt vermiyor", "iPhone Wi‑Fi’a bağlı değil", "Wi‑Fi ve Bluetooth kapalı" |
| G10 | PC'yi açıp **Şimdi bağlan**'a dokunun | Düğme bekler, bağlantı gelince uyarı kalkar |
| G11 | iOS Ayarlar → Fenpo → Yerel Ağ kapalı, Bluetooth bağlıyken Fenpo'yu açın | "Yerel ağ izni kapalı" ve **Ayarlar’ı aç** |
| G12 | Yeni Windows sürümünde telefonun fotoğraflarında albüm seçin; Fotoğraflar/Videolar süzgecini deneyin | Fotoğraflar uygulamasındaki albümler aynı adlarla (boş olanlar yok), sayılar doğru; süzgeç ve albüm birlikte çalışır |
| G13 | Dosya adının bir parçasıyla arayın (ör. `img_00`), kitaplıkta 10.000'den çok fotoğraf varken de | Büyük küçük harf fark etmez; yanıt 15 saniyeden önce gelir, aşağı kaydırınca devamı gelir |
| G14 | Ayarlar → **Fotoğraf yedekleme**'yi açın, bir fotoğraf ve bir video çekin, Fenpo'ya dönün | İkisi de PC'nin yedek klasöründe yıl/ay altında; durum "Yeni çektiklerinin hepsi bilgisayarında". Açmadan önceki fotoğraflar gitmez, Aktarımlar geçmişi dolmaz |
| G15 | Fenpo kapatılmadan arka plandayken 3 fotoğraf çekin, PC'den uzaklaşıp yaklaşın | Kayıtta `Opening Wi-Fi for the photo backup`; giden olursa kaç tane? Hiçbiri gitmezse Fenpo'yu açınca hepsi gider |
| G16 | PC'de yedeklemeyi kapatın, bir fotoğraf çekin | "Ara verildi"; PC'de açıp yeniden bağlanınca gider |
| G17 | Aynı PC'den eşleşmeyi kaldırıp yeniden eşleşin | Yedekleme kapalı gelir |
| G18 | iPhone mobil verideyken VPN ile PC'ye ulaşılıyorsa bir fotoğraf çekin | Yedekleme beklemede kalır, mobil veri kullanılmaz |
| G19 | Windows'ta iki komut ekleyin, birinde "önce sor" açık. iPhone'da PC sekmesi → **Komutlar** | İkisi görünür (Fenpo'yu yeniden açmadan); biri hemen çalışır, öbürü önce sorar; PC başlatınca bildirim yazısı |
| G20 | Komutu PC'de silip iPhone'da eski listeden çalıştırın (Bluetooth kapalıyken deneyin); PC kilitliyken de deneyin | "Bu komut bilgisayarında artık yok"; "Bilgisayarın kilitli…" |
| G21 | Kestirmeler'de **PC'de komut çalıştır** ile bir komut seçin; Fenpo kapalıyken ve iPhone kilitliyken çalıştırın | Seçicide PC'nin komutları; kilitliyken önce kilit açılması istenir, "önce sor" olan sorar. Kayıttaki `[Intents]` satırını yazın |
| G22 | Eski Windows sürümüyle bağlanıp PC sekmesine ve **Komutlar**'a bakın | "Bilgisayarındaki Fenpo bu uygulamadan eski"; geri kalan her şey çalışır |
| G23 | Uyandırma adaptörlerini bildiren Windows sürümüyle bir kez bağlanın, PC'yi uyutun, 1 dakika sonra ana ekranda **PC'yi uyandır** | Kayıtta `The PC can be woken through …` ve `Wake signal sent`; PC uyanır, Fenpo bağlanır |
| G24 | G23'ü PC 30 dakika ve bir gece uyuduktan sonra tekrarlayın | Kaç dakikadan sonra uyanmadığını yazın (yönlendirici adresi unutunca çalışmaz, beklenen) |
| G25 | Kestirmeler'de **PC'yi uyandır**, Fenpo kapalıyken | PC uyanır |
| G26 | Ana ekrana **Hızlı işlemler** widget'ının iki boyutunu ekleyin; açık ve koyu görünüm, renkli ve saydam ikonlar, iki dil | Yazılar sığar, PC adı ve durum doğru, düğmeler parmakla rahat basılır |
| G27 | Fenpo'yu kapatın (kaydırıp atın). PC'de metin kopyalayın, widget'ta **Panoyu al** | Fenpo açılmaz; widget "PC'nin panosu alındı" yazar, metin Notlar'a yapıştırılabilir. Kayıtta hangi süreçte çalıştığını yazın (`PasteFromPC runs in the …`). Widget süreci panoya yazamıyorsa not edin: o zaman `openAppWhenRun` gerekir |
| G28 | G27'yi PC'nin Wi‑Fi'ı kapalıyken deneyin | Widget "PC'ye ulaşılamadı" yazar, 20 saniye sonra bağlantı durumuna döner |
| G29 | Widget'ta **Panoyu gönder**, **Fotoğraf gönder**, **Dosya gönder**, **Son dosya**; Fenpo kapalıyken ve açıkken | Panoyu gönder yarım saniye Fenpo'yu açar ve gönderir; seçiciler doğrudan açılır; son gelen dosya önizlemede açılır |
| G30 | Aktarımlar'da dosya düğmesiyle iCloud Drive'dan indirilmemiş büyük bir dosya ve üç yerel dosya seçin | Hepsi gider; okunamayan varsa söylenir |
| G31 | Denetim Merkezi'nden **PC'yi kilitle**, Fenpo kapalıyken | PC kilitlenir (önceden "uygulamayı aç" hatası verebiliyordu) |
| G32 | Ayarlar → **Sorun raporu**; bir süre kullandıktan sonra açıp paylaşın | Birkaç saniyede açılır; metinde PC adı, IP, Wi‑Fi adı, dosya adı ya da numara yok (gördüğünüz varsa satırı yazın); `.txt` olarak paylaşılır |
| G33 | PC sekmesi → **Bağlantıyı kes**; Fenpo'yu kapatıp açın, iPhone'u yeniden başlatın, paylaşım menüsünden dosya gönderin, sonra **Bağlan** | Kesikken PC telefonu bağlı görmez, ana ekran "bağlantıyı kestin" yazar, paylaşım menüsü nedenini söyler; Bağlan'dan sonra Bluetooth da Wi‑Fi da kendiliğinden gelir |
| G34 | App Store'daki sürümün üstüne bu sürümü kurun; ayrıca silip temiz kurun | Güncellemede ana ekranda bir kez "Fenpo'da yenilikler", **Tamam**'dan sonra bir daha gelmez; temiz kurulumda hiç görünmez |
| G35 | Fare ve klavye'de **İşaret et**'i basılı tutup iPhone'u sağa, sola, yukarı, aşağı çevirin; yatay, dik ve yan tutarak; sonra öbür elle Sol/Sağ tık | İmleç her tutuşta aynı yöne gider, durunca durur, bırakınca kesilir; aynı anda tıklanır. Hızı az/çok geliyorsa yazın (`AirPointer.pixelsPerRadian`) |
| G36 | Klavye alanında dikte tuşuyla uzun bir paragraf söyleyin (Türkçe ve İngilizce), arada 5 saniyeden uzun susun | Metin PC'de bir kez ve doğru yazılır; tekrar eden ya da silinen parça varsa yazın |
| G37 | PC'den büyük bir dosya gönderin, yarısında PC'nin Wi‑Fi'ını kapatın, telefonda aktarımı iptal edin, Wi‑Fi'ı açın | Dosya yeniden inmeye başlamaz; PC'de aktarım bitmiş görünür |
| G38 | Fotoğraf yedekleme açıkken PC'de yedek klasörünü çıkarılmış bir USB belleğe ayarlayın, 5 fotoğraf çekin, sonra belleği takıp yeniden bağlanın | Bellek yokken fotoğraflar "bekliyor" kalır, takılınca hepsi gelir |
| G39 | PC'de **Aramalar › Numara çevir**: bir numara, bir de `*100#` gönderin; Fenpo önde, arkada ve telefon kilitliyken | Bildirimde isim ya da numara yazar; dokununca iPhone aramayı sorar. `*100#` için kodu kendinizin yazmanız gerektiği söylenir |
| G40 | Kamera PC'de açıkken **Işık** düğmesine telefondan ve PC'den basın, PC'de yakınlaştırma sürgüsünü yavaşça çekin, ön kameraya geçin | Işık iki tarafta da aynı görünür, ön kamerada söner; görüntü takılmadan yakınlaşır |
| G41 | PC'de **Dosyalar › Fotoğraf çek**: Fenpo önde, arkada ve telefon kilitliyken | Öndeyken kamera hemen, diğerlerinde bildirime dokununca açılır; fotoğraf PC'ye doğru yönde gelir |
| G42 | PC'de **Belge tara**, üç sayfa çekip kaydedin | PC'ye üç sayfalık tek PDF gelir, sayfalar A4 boyundadır |
| G43 | Kamera açıkken PC'den vazgeçin; bir de telefonda vazgeçin; bir de iOS Ayarları'nda kamera iznini kapatıp isteyin | Kamera kapanır ve nedeni yazar, PC de aynı sonucu gösterir |
| G44 | Fenpo'da bir seçici (Fotoğraf seç) açıkken PC'den fotoğraf isteyin | Seçici kapanınca kamera açılır ya da PC'de vazgeçilebilir; Fenpo takılmaz |
| G45 | Ayarlar → Ana ekran'da kartların ve kısayolların sırasını değiştirin, birkaçını gizleyin, uygulamayı kapatıp açın | Ana ekran seçtiğiniz gibi görünür ve öyle kalır; kısayolların tümü gizliyse bölüm yoktur |
| G46 | VoiceOver açıkken aynı ekranda bir satırı aşağı taşıyın ve gizleyin; yazıyı en büyük yapın | Düğmeler satırın adını söyler; satırlar üst üste binmez |
| G47 | Sekmeleri ilk kez açın, bir ekrana girip dönün; her sekmede aşağı kaydırın, açık ve koyu temada | Kartlar sırayla gelir, hiçbiri görünmez kalmaz, dönünce yeniden oynamaz; başlığın arkası kaydırınca belirir, renk geçişinde dikiş görünmez |
| G48 | Karta, satıra ve düğmeye basılı tutup bırakın; Ana ekran düzeninde bir satırı taşıyın | Kart küçülüp döner, satır parlar, taşınan satır yeni yerine kayar; bağlı değilken kapalı satırlar soluktur |
| G49 | Ayarlar → Erişilebilirlik → Hareket → Hareketi Azalt açıkken G47 ve G48’i yineleyin; PC’den telefonu çaldırın | Hiçbir şey hareket etmez, her şey hemen görünür |
| G50 | PC’de ve iPhone’da Tailscale açıkken iPhone’u Wi‑Fi’dan çıkarıp mobil veriye geçirin; Fenpo’yu açın, bir dosya gönderin, sonra Wi‑Fi’a dönün | Kartta ve bağlantı yollarında **VPN** yazar, dosya gider; fotoğraf yedekleme bu sırada bekler. Eve dönünce **Wi‑Fi** yazar. Yanlış yazıyorsa Sorun raporu’ndaki `Way to the PC` satırını yazın |
| G51 | iPhone’un Wi‑Fi’ı kapalıyken Kişisel Erişim Noktası’nı açıp PC’yi önce Wi‑Fi’dan, sonra USB kablosundan ona bağlayın | İkisinde de bağlanır ve **Hotspot** yazar; dosya gider |
| G52 | Bağlıyken PC’de bir özelliği (örneğin PC ekranını telefonda göster) kapatıp açın; PC’nin adını değiştirip yeniden başlatın | Bağlantı kopmadan özellik telefonda kaybolur ve gelir; telefon PC’nin yeni adını gösterir |
| G53 | Fenpo’yu kapatıp eşleşmiş telefonda açın; bağlantı kurulurken Ana ekran’a bakın. Bütün sekmeleri birer kez açın, bir sekmedeyken PC’de müzik başlatın, Bluetooth’u kapatıp açın | Kartlar bir kez gelir: açılışta önce “Bilgisayarımı bağla” kartı görünüp kaybolmaz, bağlantı kurulunca kartlar ikinci kez kaymaz. Sonradan gelen uyarı ve müzik kartı yalnız belirir, altındakiler yerine kayar |
| G54 | PC’de müzik çalarken PC sekmesinde **PC’nin sesi**’ni açın; kapatıp yeniden açın, sonra PC’den de başlatıp durdurun | Ses yarım saniyeden kısa sürede telefondan gelir, kesilme ve çıtırtı yoktur; iki taraftaki düğme aynı durumu gösterir. Video izlerken gecikmeyi (saniye olarak) yazın |
| G55 | Ses çalarken telefonu kilitleyip 10 dakika bekleyin; kilit ekranından ve Denetim Merkezi’nden durdurun | Kilitliyken çalmayı sürdürür, kilit ekranında “PC’nin sesi” ve PC’nin adı yazar; durdurunca PC kendi hoparlörüne döner |
| G56 | Ses çalarken telefonu arayın; bir de kulaklığı çıkarın, bir de Bluetooth kulaklık bağlayın; bir de PC’den telefonu çaldırın | Aramada ve kulaklık çıkınca durur, kendiliğinden başlamaz; yeni kulaklığa geçer; çalma sesi bitince müzik sürer |
| G57 | Ses çalarken PC’nin Wi‑Fi’ını kapatıp açın; PC’de hiçbir şey çalmazken sesi açıp 5 dakika bekleyin, sonra bir şey çalın; bir de 10 dakikadan uzun bekleyin | Bağlantı kopunca durur ve kendiliğinden başlamaz; sessizken 10 dakika açık kalır, PC’de ses çalınca hemen duyulur; daha uzun sessizlikte kapanır |
| G58 | PC’de Fenpo › Kontrol › “Telefondan kontrol” kapalıyken, sonra açıkken PC sekmesine bakın; açıkken **PC’nin ekranı**’na dokunun | Kapalıyken satır yoktur. Açıkken satır birkaç saniyede gelir; dokununca ekran 2–3 saniyede açılır, PC’de birinin baktığı yazar |
| G59 | PC’nin ekranı açıkken: dokunun, iki kez dokunun, basılı tutun, iki parmakla kaydırın, iki parmakla büyütün, büyükken tek parmakla kaydırın | Sırayla tıklar, çift tıklar, sağ tıklar, parmağın altındaki pencereyi kaydırır, büyütür, büyük resmi gezdirir. Kaydırma ile büyütme birbirine karışmaz; tıklama parmağın altına gelir (köşelerde de) |
| G60 | iPhone’u yan çevirin; bir de yön kilidi açıkken çevirme düğmesine basın; ekranı kapatın | Resim yan durumu doldurur, büyütme kaybolmaz. Kilit açıkken düğme çevirir. Kapatınca Fenpo dik durur, başka ekran yana dönmez |
| G61 | Klavye düğmesine basıp Türkçe harflerle yazın, Esc ve okları deneyin | Yazı PC’ye gider, resim klavyenin üstünde kalan yere sığar |
| G62 | İki monitörlü PC’de monitör düğmesinden ötekini seçin | 2 saniyede öteki monitör gelir, dokunmalar o monitöre gider |
| G63 | Ekran açıkken: PC’yi kilitleyin; ayarı PC’den kapatın; Wi‑Fi’ı 10 saniye kapatıp açın; Fenpo’dan çıkıp dönün | İlk ikisinde ne olduğu ve ne yapılacağı yazar, Yeniden dene çalışır. Wi‑Fi gelince ve Fenpo’ya dönünce ekran kendiliğinden yeniden açılır |
| G64 | PC’de 5 dakika hiçbir şey oynatmadan ekranı açık bırakın, sonra video oynatın | iPhone uykuya geçmez, resim donuk kalmaz, videoda akıcıdır; bozuk kareler kalmaz |
| G65 | PC sekmesi › **Notlar**: bir not yaz, PC’de Fenpo › Notlar’a bak; PC’de değiştir, sil, yeni not yaz | Her değişiklik birkaç saniyede öteki yanda görünür, son değişen en üsttedir |
| G66 | Wi‑Fi’ı kapatıp iPhone’da bir notu, PC’de aynı notu değiştirin; birini silin; Wi‑Fi’ı açın | Son değişiklik iki yanda da kalır, silinen iki yandan da gider |
| G67 | Notu kopyalayın; silip **Geri al**’a dokunun; çok uzun bir yazı yapıştırın (4.000 karakterden fazla) | Kopya panoda olur. Geri alınan not PC’de de döner. Uzun yazıda uyarı çıkar, kaydetme kapalıdır |
| G68 | Eşleştirmeyi kaldırıp yeniden eşleştirin; bir de iPhone’u yeniden başlatıp kilidi açmadan PC’yi yaklaştırın, sonra açın | Notlar yerindedir, hiçbiri kaybolmaz |
| G69 | Büyük bir dosyayı (500 MB+) PC’ye gönderirken Aktarımlar’da duraklat düğmesine basın; PC’ye bakın; 1 dakika sonra sürdürün | İki yanda da duraklatıldı yazar, bayt ilerlemez. Sürdürünce kaldığı yerden gider, dosya sağlamdır, geçmişte bir kez görünür |
| G70 | Aynısını PC’den gelen dosyayla ve PC’deki düğmeyle yapın: iPhone’da duraklatıp PC’den sürdürün, PC’de duraklatıp iPhone’dan sürdürün | Dört yolda da öteki yan 1–2 saniyede uyar |
| G71 | Duraklatılmışken Wi‑Fi’ı 15 dakika kapatıp açın; bir de Wi‑Fi kapalıyken duraklatın ve sürdürün | Duraklatılan aktarım bitmez, bağlanınca durumu iki yanda aynıdır |
| G72 | PC’den gelen dosya duraklatılmışken Fenpo’yu uygulama değiştiriciden kapatıp açın | Dosya listede duraklatılmış durur, sürdürünce kaldığı yerden gelir |
| G73 | Büyük aktarımı duraklatıp iPhone’u kilitleyin; bir de Paylaş’tan gönderirken PC’de duraklatın | Canlı etkinlikte ve paylaşım penceresinde duraklatıldığı yazar; Fenpo arka planda pil harcamaz |
| G74 | PC sekmesinde **Bilgisayarın durumu** kartına bakın, PC’de ağır bir iş başlatın (Görev Yöneticisi ile karşılaştırın) | 2–3 saniyede sayılar gelir ve değişir; işlemci, bellek ve disklerdeki boş yer yaklaşık aynıdır |
| G75 | Kart görünürken başka sekmeye geçin, telefonu kilitleyin, 1 dakika sonra dönün; bir de Wi‑Fi kapalıyken yalnız Bluetooth ile bakın | PC kart görünmezken bir şey göndermez (PC günlüğü), dönünce yeni sayılar gelir; Bluetooth’ta da gelir |
| G76 | PC’de Fenpo › Komutlar’da birkaç komuta simge ve renk seçip iPhone’da PC sekmesi › **Komutlar**’a bakın; açık ve koyu görünümde, büyük yazıyla da | Komutlar düğme olarak yan yana durur, simge ve renk PC’dekine benzer, seçilmemiş olan sade renktedir; uzun ad üç satıra kadar sığar |
| G77 | Komut düğmelerine basın; onay isteyen bir komutu deneyin; Wi‑Fi ve Bluetooth kapalıyken bakın | Basılan düğmede dönen işaret çıkar, komut bir kez başlar; onaylı komut önce sorar; bağlı değilken düğmeler soluktur ve çalışmaz |
| G78 | 1.0 kurulu iPhone’u bu sürüme güncelleyip açın; bir de yeni kurun | Güncellemede Ana sayfada yenilikler kartı bir kez çıkar (ekran, ikinci ekran, ses, mikrofon, oyun kolu, notlar, duraklatma, komut düğmeleri), **Tamam** deyince gelmez; yeni kurulumda hiç çıkmaz |
| G79 | Eski bir Windows Fenpo’suna bağlanın | Ses, ekran, not ve durum satırları görünmez, PC sekmesinde güncelleme notu çıkar; eskiden çalışan her şey çalışır |
| G80 | **Önceki sürümden güncelleme.** Eşleşmiş bir iPhone'da Fenpo'yu bu sürüme güncelle, aç | PC yeniden eşleştirme istemeden bağlanır (Wi-Fi ve Bluetooth). Fotoğraf yedekleme ve komutlar olduğu gibi durur, Dosyalar'daki yer değişmez. Ana Sayfa aynı görünür; Ayarlar › Bilgisayarlar'da yalnız "Bilgisayar ekle" vardır |
| G81 | **İkinci PC.** Ayarlar › Bilgisayarlar › Bilgisayar ekle, ikinci PC'nin kodunu okut, Bluetooth adımını bitir | İkinci PC bağlanır, birincisi "bağlı değil" der. Ana Sayfa'da adın yanında ok çıkar; menüde iki PC ve "Bilgisayar ekle" durur. Ayarlar ikisini listeler, kullanılan işaretlidir |
| G82 | **PC değiştir.** Menüden birinci PC'yi seç, sonra ikinciye dön; Wi-Fi kapalıyken de dene | Birkaç saniye içinde seçilen PC'ye Bluetooth ve Wi-Fi'dan bağlanır, öbürü telefonun gittiğini görür. Kod yeniden sorulmaz. Pil, çalan şarkı ve komutlar seçilen PC'nindir |
| G83 | **Aktarım sürerken değiştir.** Büyük bir dosya gönderirken öbür PC'yi seç | Fenpo sorar. "Durdur ve geç" ile aktarım ilk PC'de iptal görünür, ikincisine hiçbir şey gitmez. Vazgeçince aktarım sürer |
| G84 | **Duraklatılmış aktarım.** A PC'sinden gelen bir aktarımı duraklat, B'ye geç, sonra A'ya dön ve sürdür | B'deyken aktarım listede yoktur, soru da çıkmaz. A'ya dönünce duraklatılmış olarak geri gelir ve kaldığı yerden sürer |
| G85 | **Ses, ekran ve kamera.** PC'nin sesi çalarken, PC'nin ekranı açıkken, iPhone web kamerasıyken ve iPhone ekranı PC'de gösterilirken öbür PC'ye geç | Hepsi biter: ses susar, ekran sayfası kapanır, kamera durur, ekran yayını birkaç saniye içinde "başka bir bilgisayar kullanıyor" diyerek sonlanır. Yeni PC'de kendiliğinden başlamazlar |
| G86 | **Dosyalar uygulaması.** Dosyalar'da A PC'sinin bir klasörünü aç, Fenpo'da B'ye geç | A'nın yeri kaybolur, B'ninki kendi adıyla gelir ve yalnız B'nin klasörlerini gösterir. A'ya dönünce tersi olur |
| G87 | **Paylaş sayfası, widget ve Kısayollar.** B etkinken Fotoğraflar'dan paylaş, widget'a bak, A'nın bir komutunu çalıştıran kısayolu çalıştır | Paylaş sayfası ve widget B'nin adını yazar, dosya B'ye gider. A'nın komutu çalışmaz; başka bir bilgisayar için olduğunu söyler |
| G88 | **Fotoğraf yedekleme.** A için aç, B'ye geç, fotoğraf çek, A'ya dön | B'de anahtar kapalıdır ve fotoğraf B'ye gitmez. A'ya dönünce yeni fotoğraf A'ya yedeklenir |
| G89 | **Notlar.** A'ya bağlıyken bir not yaz, B'ye geç | Not B'de de görünür; B'de yazılan not A'ya dönünce orada da görünür |
| G90 | **Eşleştirmeyi kaldır.** İki PC eşliyken etkin olanı kaldır; yeniden ekleyip bu kez etkin olmayanı kaldır | İlkinde Fenpo öbür PC ile sürer. İkincisinde bağlantı hiç kesilmez. Kaldırılan PC'nin Bluetooth aygıtı iOS Ayarları'ndan da gider, öbürününki kalır |
| G91 | **Aynı PC'yi yeniden eşleştir.** İki PC varken etkin olmayanın kodunu yeniden okut | Listede bir kez durur ve etkin olur; Bluetooth seçicisi açılmadan eski aygıtla bağlanır |
| G92 | **Bildirimler.** İki PC de Bluetooth ile eşli ve açıkken, B etkinken iPhone'a bir mesaj gelsin | B bildirimi gösterir. A da Bluetooth eşleşmesi sürdüğü için gösterebilir; ne olduğunu not et (DECISIONS #92, ANCS etkin PC'ye bağlı değildir) |
| G93 | Oyun kolu. PC’de telefondan klavye ve fare kabul edilirken PC sekmesi › **Oyun kolu**’nı açın; PC’de “Oyun kumandalarını ayarla” (joy.cpl) penceresine bakıp her düğmeye, iki çubuğa ve iki tetiğe basın | Ekran yan döner; PC’de bir Xbox kumandası görünür, her düğme kendi yerinde yanar, çubuklar kenara kadar gider ve bırakınca ortaya döner. PC’de sürücü yoksa ekran “Klavye tuşları” der ve basışlar tuş olarak gider |
| G94 | Bir oyunda iki başparmakla ve iki işaret parmağıyla aynı anda oynayın; 10 dakika sürdürün | Aynı anda basılan düğmeler ve çubuklar birbirini bozmaz, takılı kalan düğme olmaz; gecikmeyi (hissedilen) ve telefonun ısınmasını yazın |
| G95 | Oyun titreşim gönderirken; bir de telefona Bluetooth’tan gerçek bir oyun kolu bağlayıp onunla oynayın | Telefon titrer; gerçek kol bağlıyken basışlar PC’ye gider, titreşimi varsa telefon yerine o titrer |
| G96 | Bir düğme basılıyken Fenpo’dan çıkın, telefonu kilitleyin, PC’nin Wi‑Fi’ını kapatın | PC’de düğme basılı kalmaz, oyun kolu kaybolur; dönünce yeniden açılır |
| G97 | Mikrofon. PC sekmesinde **iPhone’u mikrofon yap**’u açın (ilk kez), izin verin; PC’de sanal kablo kuruluyken ve kurulu değilken | iOS bir kez sorar, metin bilgisayara mikrofon olmayı da söyler. Kablo varken seçilecek mikrofonun adı, yokken nasıl kurulacağı yazar; konuşunca çubuk oynar, turuncu nokta yanar |
| G98 | Zoom ya da Discord’da o mikrofonu seçip konuşun; susturup açın; PC’nin sesi telefonun hoparlöründen çalarken de deneyin | Ses temiz ve kesintisiz gelir, susturunca tam sessizdir; karşı taraf kendi sesini yankı olarak duymaz. Gecikmeyi yazın |
| G99 | Mikrofon açıkken telefonu kilitleyip 10 dakika bekleyin; sonra telefonu arayın ve aramayı bitirin | Kilitliyken sürer. Aramada duraklar ve kart öyle der, arama bitince sürer |
| G100 | **Müzik için ham ses**’i açıp yakında müzik çalın; mikrofon açıkken anahtarı birkaç kez değiştirin | Ham seste müzik kesilmeden gelir; değiştirince bir saniyeden kısa ara olur, bağlantı kopmaz |
| G101 | Mikrofonu PC’den başlatın: Fenpo öndeyken, arkadayken ve telefon kilitliyken; bir de bildirime hiç dokunmayın | Öndeyken hemen açılır; diğerlerinde bildirime dokununca. Dokunulmazsa bir dakika içinde vazgeçilir, mikrofon kendiliğinden açılmaz |
| G102 | iOS Ayarları’nda mikrofon iznini kapatıp açmayı deneyin; mikrofon açıkken PC’nin Wi‑Fi’ını kapatın; kulaklık takıp çıkarın | İzin yokken nedeni ve Ayarlar düğmesi çıkar; bağlantı kopunca kapanır, kendiliğinden başlamaz; kulaklıkla ses telefonun mikrofonundan (kabloluda kulaklığınkinden olabilir) sürer |
| G103 | Mikrofon, PC’nin sesi ve çaldırma birlikte: ikisi açıkken PC’den telefonu çaldırın, sonra birini kapatın | Çalma sesi biter, ötekiler sürer; birini kapatmak öbürünü susturmaz |
| G104 | İkinci ekran. PC’de ekran sürücüsü varken PC sekmesi › **iPhone’u ikinci ekran yap**; dik ve yan tutun | PC’de yeni bir ekran belirir, resim iPhone’un ekranını şeritsiz doldurur, yazılar basık görünmez; döndürünce bir-iki saniyede yeni biçime geçer. PC’de sürücü yoksa satır görünmez |
| G105 | PC’de bir pencereyi ikinci ekrana sürükleyin, iPhone’dan dokunun, kaydırın, yazın | Dokunuş ikinci ekranda parmağın altına gelir; düğmeler altı saniyede küçülür, oka dokununca döner |
| G106 | Ekran menüsünden **PC’nin ekranı** ile **İkinci ekran** arasında geçin; Fenpo’dan çıkıp dönün; ekranı kapatın | Geçişler çalışır, çok ekranlı PC’de önceki ekran seçimi korunur; dönünce ikinci ekran yeniden gelir; kapatınca PC’den ekran kalkar ve pencereler ana ekrana döner |
| G107 | İkinci ekran açılamazken (PC’de sürücüyü devre dışı bırakıp hemen deneyin) | “İkinci ekran açılmadı” yazar, **PC’nin ekranını göster** normal görünümü açar |
| G108 | Oyun kolu, mikrofon ve ikinci ekranı koyu ve açık temada, iPhone dili English iken, en büyük yazıyla ve Hareketi Azalt açıkken gezin; iPad’de de açın | Metinler sığar ve çevrilidir; Hareketi Azalt’ta bir şey kaymaz. iPad’de Fenpo iPhone uygulaması olarak açılır, ikinci ekran o pencere kadardır |
| G109 | Fenpo Ayarlar › **Depolamayı PC’de göster**’i açın, PC’de Genel bakış’a bakın; sonra kapatın. Bir de Tailscale ile evin dışından bağlıyken açın | Aynı ağda dolu alan görünür ve iPhone Ayarları’ndaki sayıya yakındır; kapatınca PC’den kalkar; Tailscale’de hiç gitmez |
| G110 | iPhone Ayarlar › Fenpo › Dil’den sırayla Deutsch, Español, Français, Italiano, Português, Русский seçin | Uygulama, widget, Paylaş menüsü, Kestirmeler ve izin pencereleri o dilde; taşan yazı yok |
| G111 | PC’nin sesi çalarken ve PC’nin ekranı açıkken iPhone’u aynı evdeki başka bir Wi‑Fi’a (ör. 2,4 ve 5 GHz ayrı adlı) geçirin; bir de PC’de Ethernet’ten Wi‑Fi’a geçin | Hiçbiri kapanmaz: ses en çok birkaç saniye susar, ekranda son resim durur ve sürer; ana ekranda “bağlı değil” görünmez. Kayıtta `The session goes on over …`. Aranın süresini yazın |
| G112 | G111’i kamera web kamerası olarak çalışırken, mikrofon açıkken ve 500 MB’lık bir aktarım sırasında yapın | Kamera ve mikrofon durmaz, PC’deki görüntü sürer; aktarım üç-dört saniye içinde kaldığı yerden devam eder |
| G113 | Yönlendiricinin Wi‑Fi’ını 5 saniye, sonra bir kez de 30 saniye kapatın; kapalıyken bir bağlantı gönderin ve dokunmatik yüzeye dokunun | 5 saniyede hiçbir şey kapanmaz; bağlantı Bluetooth’tan ya da dönünce bir kez açılır, eski tıklamalar sonradan gelmez. 30 saniyede bugünkü gibi kopar ve yeniden bağlanır |
| G114 | Bağlıyken Fenpo’yu arkaya atın; bir de Ayarlar’dan **Bağlantıyı kes** ve başka PC’ye geçin | PC iPhone’un Wi‑Fi’dan ayrıldığını hemen görür, 12 saniye beklemez |
| G115 | Fenpo Windows’ta bağlıyken PC’de Fenpo’yu kapatıp açın; bir de `CAPABILITY_SESSION_RESUME` bilmeyen eski sürümle deneyin | Oturum baştan başlar, her şey yeniden açılabilir; eski sürümle her şey bugünkü gibidir |
| G116 | PC’de bir haber sayfası, sonra yarısına gelinmiş bir YouTube videosu açıkken iPhone’da PC sekmesine geçin; düğmeye dokunun | “Bilgisayarda açık” kartında başlık, tarayıcı ve videoda kaldığın yer; dokununca sayfa Safari’de, video (yüklüyse) YouTube’da aynı yerden açılır |
| G117 | PC’de gizli pencere öndeyken, tarayıcı kapalıyken ve PC’deki Fenpo’da izin kapalıyken G116; PC sekmesi açıkken başka sayfaya geçip iPhone’da beklemeyi de deneyin | Kart görünmez; beklerken kendiliğinden değişmez, sekmeye dönünce ya da Fenpo’yu yeniden öne alınca (5 saniye sonra) yenilenir |
| G118 | Kestirmeler’de **Bilgisayardaki sayfayı aç**’ı çalıştırın: Fenpo kapalıyken, PC’ye bağlı değilken, açık sayfa yokken | Fenpo öne gelir ve sayfayı açar; olmuyorsa kısa bir mesaj nedenini söyler |
| G119 | Safari’de bir YouTube videosunu yarısına kadar izleyip Paylaş → Fenpo → **PC’de aç**; bir de Vimeo’da, reklam oynarken, sıradan bir sayfada ve YouTube uygulamasından | Safari’den gidince PC’de video kaldığın yerden başlar; reklamda ve uygulamadan baştan. Sıradan sayfa bugünkü gibi açılır, paylaşım sayfasında fazladan dosya görünmez |
| G120 | Fenpo Kamera çalışırken kamera ekranında **4K**’ya, sonra **1080p**’ye dokunun; bir de PC’den seçin. PC’de Fenpo Kamera’yı 4K açan bir uygulamada (OBS) bakın | Görüntü bir saniyeden kısa donup yeni boyutta sürer, bağlantı kapanmaz; yakınlaştırma ve ışık korunur. İki taraftaki seçim aynı kalır. OBS 3840 × 2160 gösterir, yazılar 1080’den belirgin nettir |
| G121 | 4K’da 15 dakika bırakın; telefonu dik ve yan tutun. Fenpo Kayıt’taki `Camera bitrate`, `frames dropped` ve `Thermal state` satırlarını gönderin | Dikken de akıcıdır (ortası kırpılır). Isınınca 1080p’ye iner, ekranda nedeni yazar; soğuyunca yeniden seçilebilir |
| G122 | 4K’dayken ön kameraya geçip dönün; 4K’sı olmayan bir iPhone’da da bakın (ör. ön kamerası 4K olmayan) | 4K’sı olmayan kamerada 1080p gönderilir ve seçim görünmez, geri dönünce 4K sürer. Hiç 4K’sı yoksa seçim hiç görünmez |
| G123 | 4K’da telefonu yönlendiriciden uzaklaştırın, sonra yaklaşın | Görüntü takılmak yerine yumuşar, 10 Mbps’in altına inmez; yaklaşınca yarım dakikada düzelir |
| G124 | Ana ekran › **Fotoğraf gönder** (ilk kez): izin verin; bir de yalnız seçtiğiniz fotoğraflara izin verin, bir de reddedin | Açıklama, sonra iOS sorusu; en yeni fotoğraflar kart olur. Sınırlı izinde yalnız seçilenler. Reddedince düğme doğrudan fotoğraf seçiciyi açar |
| G125 | Bir fotoğrafı düz yukarı, sağa ve sola çapraz, hızlı ve orta hızda fırlatın; yavaşça yukarı çekip bırakın; yana kaydırın | Kart parmağın yönünde ve hızında çıkar, hafif titreşim olur, sıradaki öne gelir; PC’de aynı yerden, aynı yönde uçarak girer. Yavaş bırakılan yaylanıp döner, yana kaydırma göndermez |
| G126 | Art arda beş fotoğraf fırlatın; birinde PC’nin Wi‑Fi’ını kapatın; iCloud’da duran (telefonda olmayan) bir fotoğrafı da deneyin | Hepsi asıl boyutuyla PC’de. Ulaşmayan bir mesajla öne geri gelir. iCloud’daki inince gider |
| G127 | G125’i `CAPABILITY_THROW` bilmeyen eski Windows sürümüyle, VoiceOver açıkken ve Hareketi Azalt açıkken yapın | Eski sürümde sıradan aktarım gibi gelir. VoiceOver kartı “Fotoğraf, tarih, kaçıncı” diye okur, yukarı/aşağı kaydırınca değişir, **Bilgisayarına gönder** eylemi gönderir. Hareketi Azalt’ta kart uçmaz, solar |
| G128 | **Kitaplıktan seç**’e dokunun; ayrıca koyu tema, en büyük yazı ve yatay/dikey uzun fotoğraflar (panorama, ekran görüntüsü) | Kart ekranı kapanır, seçici açılır. Kartlar fotoğrafın biçiminde ve düğmelerin arasında kalır |

## Pano, Fenpo'yu açmadan

Ne beklendiği ve iOS'un neye izin verip vermediği: [CLIPBOARD.md](CLIPBOARD.md). Windows'ta Fenpo açık (tepside de olur) ve **Pano paylaşımı** açık olsun. Her testten önce iPhone'da Fenpo'yu açıp kapatın ki Bluetooth bağlı olsun; Geliştirici → Durum'da **BLE** `ready` görünmeli. Panoyu kontrol etmek için Notlar'da yeni bir nota yapıştırın. Kayıtta `[Clipboard]`, `[Services]`, `[BLE]`, `[AppModel]` satırlarına bakın; kayıt pano içeriğini yazmaz, sadece türünü ve boyunu.

**PC → iPhone**

PC'nin kopyası iPhone'a **sadece Fenpo açıkken** gelir. Build 89'da C2 başarısız oldu ve Buğra bunu kabul etti. C2–C5 ve aşağıdaki tablo, ileride sebebe bakılırsa diye duruyor; bugün beklenen sonuç "gelmez".

| # | Adım | Beklenen | Olmazsa kayıtta neye bakılır |
|---|---|---|---|
| C1 | Fenpo açıkken PC'de bir kelime kopyalayın | Notlar'a aynı kelime yapışır; kayıtta `Clipboard from PC over BLE: text …, app active, … written` | — |
| C2 | Fenpo'dan başka uygulamaya geçin (kapatmayın), 1 dakika bekleyin, PC'de bir kelime kopyalayın, 5 saniye sonra Notlar'a yapıştırın | Build 89: **gelmedi** (beklenen, kabul edildi). Fenpo açıkken Ana Sayfa'da **PC'den yapıştır** onu getirir | Aşağıdaki tablo |
| C3 | iPhone'u kilitleyin, 5 dakika bekleyin, PC'de bir kelime kopyalayın, kilidi açıp Notlar'a yapıştırın | C2 gibi: gelmez | Aşağıdaki tablo |
| C4 | C2'yi bir parola yöneticisinden kopyalanan parolayla yapın | iPhone'a gelir; 2 dakika sonra panodan kendiliğinden silinir, Mac'e geçmez. Kayıtta `…, sensitive` | Windows parola yöneticisinin işaretlediği içeriği hiç göndermiyorsa kayıtta satır olmaz; bu da doğru |
| C5 | Fenpo arka planda, PC'de bir ekran görüntüsünün bir kısmını kopyalayın (Win+Shift+S, 512 KB'tan küçük) | Notlar'a resim yapışır. Kayıtta sırayla `Wi-Fi wanted by PC for Clipboard`, `Wi-Fi channel open for the PC after … s` (10 sn'den az olmalı), `Clipboard item over Wi-Fi … after the PC asked`, `Clipboard from PC over Wi-Fi: image …` | `Wi-Fi channel for the PC failed`: Wi‑Fi yolu kapalı. `open … after 12.0 s`: PC 10 sn bekleyip vazgeçmiş. `Closing Wi-Fi without the clipboard item`: PC göndermedi (Windows kaydı) |
| C6 | Fenpo arka planda, PC'de bir kelime kopyalayın, sonra iPhone'da başka bir şey kopyalayın, Fenpo'yu açın | iPhone'da kopyaladığınız ezilmez | — |

C2/C3 başarısızsa iPhone kaydındaki satırlar hangi durum olduğunu söyler:

| Kayıtta | Anlamı |
|---|---|
| PC'nin kopyası anında hiçbir `[BLE] Received clipboard` satırı yok; Fenpo'yu açınca `Front again after … : BLE connecting` ya da `PC Hello missing` | Bluetooth kanalı askıdan sonra ayakta değildi. Windows kaydında `Clipboard … sent to the phone` satırı olmaz (ya da `Clipboard item not sent` olur) |
| `Front again after … : BLE ready …; over BLE meanwhile: nothing` ve Windows kaydında `Clipboard text sent to the phone` | PC gönderdi ama iOS uygulamayı uyandırıp iletmedi |
| `Dropped a BLE message from the PC: the channel key is not set yet` | Uygulama Bluetooth için yeniden başlatıldı ama anahtar henüz yüklenmemişti |
| `Clipboard from PC over BLE: …, app background; … did not stick` | Mesaj geldi, iOS arka plandaki yazmayı kabul etmedi. Fenpo'yu açınca `Clipboard from PC written on return to the front` gelmeli |
| `… written` ama Notlar'a eski içerik yapışıyor; belki `Pasteboard changed again after the background write` | iOS yazmayı sonradan geri aldı |
| `Restoring 1 peripheral(s): connected, tx notifying` ve sonra `Already subscribed to tx; sending Hello` | iOS Fenpo'yu Bluetooth için yeniden başlattı ve kanal kendiliğinden ayağa kalktı (iyi) |

**iPhone → PC**

| # | Adım | Beklenen |
|---|---|---|
| C7 | Fenpo Ayarlar → **Açılınca panoyu gönder: Sor**. Safari'de bir kelime kopyalayın, Fenpo'yu açın | Ana Sayfa'da "Panoda yeni bir şey var" kartı ve **Yapıştır** düğmesi; iOS izin sormaz. Dokununca PC'nin panosunda aynı kelime, kart kalkar. Kayıtta `Clipboard on open: … : offer` |
| C8 | C7'yi tekrarlayıp kartı **X** ile kapatın, Fenpo'yu kapatıp açın | Aynı pano için kart bir daha çıkmaz |
| C9 | Ayarlar → **Otomatik**. iOS Ayarlar › Uygulamalar › Fenpo › Diğer Uygulamalardan Yapıştır: **Sor**. Bir şey kopyalayıp Fenpo'yu açın | iOS bir kez sorar; İzin Ver'e basınca "Pano PC’ye gitti". Reddet'e basınca "Pano okunamadı …" uyarısı ve aynı pano için bir daha sorulmaz |
| C10 | C9'u Diğer Uygulamalardan Yapıştır: **İzin Ver** ile | Hiç sormadan gider |
| C11 | Otomatik açıkken bir SMS kodunu (ör. 482913) ya da parola yöneticisinden bir parolayı kopyalayıp Fenpo'yu açın | Kendiliğinden gitmez, kart "Parola veya kod olabilir" der. Yapıştır'a basınca PC'ye gider ama PC'nin pano listesinde görünmez |
| C12 | Fotoğraflar'da bir fotoğrafı kopyalayın (Paylaş → Kopyala), Fenpo'yu açıp kartta Yapıştır | PC'nin panosunda resim (512 KB'a sığacak kadar küçültülmüş) |
| C13 | Ayarlar → **Arkaya iki dokun** sayfasındaki adımlarla kestirmeyi kurun. Başka bir uygulamada metin kopyalayıp telefonun arkasına iki kez dokunun | İlk seferde Kestirmeler pano izni ister (Her Zaman İzin Ver). Fenpo açılmadan PC'de aynı metin. Kayıtta `SendTextToPCIntent runs in the app process` |
| C14 | Ayarlar → Eylem Düğmesi → Kestirme → Fenpo → **Panoyu PC’ye gönder** (iPhone 15 Pro ve sonrası); ya da Denetim Merkezi'ne **Panoyu gönder** | Fenpo bir an açılır, pano gider |
| C15 | Notlar'da metin seçip Paylaş → Fenpo → **PC panosuna kopyala**; Safari'de bir sayfayı paylaşıp aynı düğme; Fotoğraflar'da tek fotoğrafla aynı düğme | Üçünde de PC'nin panosunda metin, bağlantı, resim |
| C16 | Fenpo Ayarlar → **Pano paylaşımı** kapalıyken C1 ve C7 | iPhone panosu değişmez (kayıtta `ignored … sharing is off`), kart çıkmaz |
| C17 | C7–C11'i koyu temada ve iPhone dili English iken | Kart, Ayarlar satırı ve Arkaya iki dokun sayfası iki temada ve iki dilde düzgün |

# TestFlight

Yükleme GitHub Actions'tan yapılır, Mac gerekmez. App Store Connect'te uygulama kaydı (`com.fenpo.app`) ve API anahtarı Buğra'da; repo secret'ları `ASC_KEY_ID`, `ASC_ISSUER_ID`, `ASC_KEY_P8`, `APPLE_TEAM_ID`.

## Yüklemek

1. GitHub → **Actions → iOS → Run workflow**: dal `ios`, **Send a Release build to storeasy** işaretli.
2. Önce testler koşar (Windows çekirdeği, simülatör, ekran görüntüleri). Geçerlerse **Send to storeasy (TestFlight)** işi Release arşivini API anahtarıyla imzalar (uygulama, paylaşım uzantısı, widget'lar, App Group), `.ipa` olarak dışa aktarır ve storeasy'ye (storeasy.milvasoft.com, Fenpo uygulaması) gönderir. `.ipa` çalışmanın `ipa-<run_number>` artifact'ında 14 gün durur.
3. storeasy paketi denetler, App Store Connect'e kendisi yükler, Apple işlemeyi bitirince build'i Fenpo'nun teslim kuralındaki dahili TestFlight grubuna ekler. İncelemeye hiçbir şey göndermez. Kural kapalıysa ya da denetim uyarı verirse paket storeasy'de **Bekletiliyor** durumunda kalır; storeasy → Paketler'den elle teslim edilir.
4. storeasy işi GitHub'ın OIDC belirteciyle tanır (Fenpo uygulamasında güvenilir yayıncı kuralı: `Milvasoft/fenpo`, `.github/workflows/ios.yml`, dal `ios`). Repoda storeasy için secret yok. Başka bir daldan çalıştırılan iş storeasy'de reddedilir.
5. İşin özetinde sürüm ve derleme numarası yazar: `Fenpo 0.1.0 (<run_number>) from <commit>`. Derleme numarası iş akışının çalışma numarasıdır, her yüklemede artar.

Şifreleme beyanı Info.plist'te: `ITSAppUsesNonExemptEncryption = NO`. Fenpo sadece Apple'ın Network.framework'ündeki TLS'i ve CryptoKit'teki AES-GCM'i kullanıyor. App Store Connect bu yüzden her build'de soru sormaz.

## Mac'ten yüklemek (yedek)

Actions çalışmazsa, Xcode'u Milvasoft ekibinde oturum açmış bir Mac'te:

```bash
git checkout <commit>
ios/scripts/archive-testflight.sh
```

Burada derleme numarası commit sayısıdır (`git rev-list --count HEAD`). İki yolu karıştırırsanız App Store Connect, daha küçük numaralı build'i reddeder.

## Sorunlar

| Belirti | Ne yapmalı |
|---|---|
| Arşivde `No signing certificate` ya da `Cloud signing permission error` | API anahtarının rolü bulut imzalamaya yetmiyor olabilir. App Store Connect → Kullanıcılar ve Erişim → Entegrasyonlar'da anahtarın rolünü **Admin** yapın ya da "Bulutta yönetilen dağıtım sertifikalarına erişim" iznini verin, sonra yeniden çalıştırın |
| `No profiles for 'com.fenpo.app.share' were found` | Kimlik hesapta kayıtlı (bkz. DECISIONS #26). `-allowProvisioningUpdates` profilleri kendisi oluşturur; yine de olmazsa logu (`testflight-logs`) Buğra'ya gönderin |
| **Send to storeasy** adımı `OIDC token did not match` (çıkış kodu 3) | İş `ios` dışındaki bir daldan çalıştı ya da storeasy'deki güvenilir yayıncı kuralı değişti. storeasy → Fenpo → Paket alma → Güvenilir yayıncılar'da son denemenin claim'lerine bakın |
| **Send to storeasy** adımı `Rejected` (çıkış kodu 2) | storeasy denetimi geçmedi (bundle id, derleme numarası, imza, Xcode/SDK alt sınırı). Ayrıntı storeasy → Paketler'de |
| Yükleme `ITMS-91053` (gizlilik bildirimi) uyarısı | `ios/Shared/PrivacyInfo.xcprivacy` eksik bir API nedeni bildiriyor; uyarı metnini Buğra'ya gönderin |
| Yükleme "bundle version must be higher" | Daha büyük numaralı bir build zaten var; iş akışını yeniden çalıştırmak numarayı artırır |

## Uzaktan kontrol girişi

| # | Adım | Beklenen | Sonuç |
|---|---|---|---|
| U1 | PC'de Kontrol › Uzaktan kontrol kapalıyken PC sekmesini açın, **Uzaktan kontrol**'e dokunun, bilgisayarda **İzin ver** deyin | Satır PC kartının altındadır; telefon "Bilgisayarında izin ver" der, izin verince görüntü yeniden dokunmadan gelir | |
| U2 | Aynısını yapıp bilgisayarda **Şimdi değil** deyin; bir kere de 1 dakika yanıt vermeyin | Telefon bilgisayarın izin vermediğini söyler, **Yeniden dene** çıkar | |
| U3 | Soru bilgisayarda dururken telefonda ekranı kapatın | Bilgisayardaki soru kaybolur | |
| U4 | Eski bir Fenpo for Windows ile (1.0.14 ve öncesi, ekran izni kapalı) dokunun | Bilgisayarda Fenpo'yu güncellemenizi ya da izni açmanızı söyler | |
| U5 | Yalnızca Bluetooth ile bağlıyken PC sekmesine bakın | Satır durur, altında Wi-Fi gerektiği yazar | |
| U6 | PC'nin ekranını açın, bilgisayarda video oynatın, pencere sürükleyin; aynısını Tailscale üzerinden ve zayıf Wi-Fi'da yapın | Görüntü akıcıdır, takılınca geriden gelmez, bozuk kare kalmaz; PC kaydında "go as datagrams" yazar | |
| U7 | PC'nin ekranında bir pencereyi ve bir metin seçimini basılı tutup sürükleyin; üstteki imleç düğmesini açın, imleci oynatın, dokunun, iki parmakla dokunun, sürükleyin; görüntüyü büyütüp imleci kenara götürün | Dokunuş dokunulan yere, imleç düğmesi açıkken imlecin olduğu yere tıklar; büyütülmüş görüntü imleci izler; parmak kalkınca düğme basılı kalmaz. Denenmedi |
| U8 | Klavyede Ctrl'ye dokunup "c" yazın; Shift ve sağ ok; Kısayollar'ın her satırı; F5; Türkçe harfler | Ctrl, Alt ve Shift bir tuş boyunca basılı kalır, sonra söner; kısayollar Windows'taki işini yapar; "c" alanda kalmaz. Denenmedi |
