# Kararlar

Alınmış kararların tek listesi. Bir karar değişirse eskisinin üstü çizilmez, yeni bir madde eklenir ve eskisine "yerini aldı: #n" yazılır. Tarihler 2026.

## Ürün

| # | Tarih | Karar | Neden |
|---|---|---|---|
| 1 | 15 Ekim | Ad **Fenpo** (fenestra + pomum). Alan adı veya paket adı çakışırsa yedek **FenpoLink** | Özgün, kısa, okunuşu tek türlü |
| 2 | 15 Ekim | Logo **Çekirdek** (`design/logo/svg/1-cekirdek.svg`). Diğer konseptler kayıt için duruyor | 16 px'te en iyi okunan işaret, Apple ve Microsoft logolarından uzak |
| 3 | 15 Ekim | Renk sistemi: Mürekkep `#1B1F3B`, Çiçek `#E8577E`, Yaprak `#2F8F6B`, Alacakaranlık `#4E54C8`, Cam `#DCE6F5`, Pervaz `#F6F7FB` | `design/logo/logos.html` |
| 4 | 15 Ekim | Üç uygulamada da **tema** (Sistem, Açık, Koyu) ve **dil** (Sistem dili, Türkçe, English) seçimi | İlk günden; sonradan eklemek her ekranı elden geçirmek demek |
| 5 | 15 Ekim | Sunucu ve hesap yok. Her şey Bluetooth ve yerel ağ üzerinden, uçtan uca şifreli | Gizlilik, maliyet, basitlik |
| 6 | 15 Ekim | Apple'ın özel protokolleri (gerçek Handoff, Universal Clipboard, iCloud) taklit edilmez | Kırılgan, App Store ve hukuk riski |
| 7 | 15 Ekim | Lisans MIT. GPL bileşenler (UxPlay) sadece ayrı çalıştırılabilir olarak | Açık kaynak, ticari kullanıma açık |

## Platformlar

| # | Tarih | Karar | Neden |
|---|---|---|---|
| 8 | 15 Ekim | **Windows:** .NET 10 LTS, WinUI 3 (Windows App SDK 2.5), MSIX, Windows 11 22H2+ | `docs/TECH-STACK.md` |
| 9 | 15 Ekim | **iPhone:** Swift 6.4, SwiftUI, iOS 18+, XcodeGen | Widget, Denetim Merkezi ve uzantılar sadece Swift ile; AccessorySetupKit iOS 18 |
| 10 | 15 Ekim | **Android de yapılacak**, iPhone ile paralel ayrı bir iş kolu olarak. Yerel **Kotlin + Jetpack Compose + Material 3**. Ayrıntılı teknoloji seçimleri Android oturumunun ilk aşamasında araştırılıp `docs/ANDROID.md`'ye yazılır | Expo/React Native elendi: işin çoğu (arka plan Bluetooth, servisler, sistem entegrasyonları) yine yerel modül olarak yazılacaktı; üç dil, iki dilden pahalı |
| 11 | 15 Ekim | Üç uygulama tek protokol konuşur: `protocol/fenpo/v1/*.proto`. İlk mesaj `Hello` ile platform ve yetenek pazarlığı | Windows tarafında platforma özel dal açmadan yeni istemci eklenebilsin |
| 12 | 15 Ekim | TLS sertifikaları ECDSA P-256 | Schannel, Network.framework ve Android'de sorunsuz |

## Geliştirme ortamı ve test

| # | Tarih | Karar | Neden |
|---|---|---|---|
| 13 | 15 Ekim | **Mac yok.** iOS kodu Windows'ta yazılır; derleme ve birim testleri **GitHub Actions macOS runner'ında** koşar. Cihaz testleri ortağın Mac'i ve bir iPhone ile yapılır | Mac almadan ilerlemek |
| 14 | 15 Ekim | iOS cihaz testi geliştirme bitince değil, **kilometre taşlarında** yapılır: (1) S4 ve S6 spike'ları, (2) eşleşme + dosya aktarımı, (3) pano ve paylaşım menüsü | En büyük iOS riskleri (arka plan Bluetooth, AccessorySetupKit) cihaz görmeden doğrulanamaz; geç fark edilirse mimari değişir |
| 15 | 15 Ekim | Gerçek uçtan uca test ortamı Buğra'nın PC'si ve iPhone'u. Ortak Mac'te derleyip **TestFlight** ile gönderir. Bunun için Apple Developer Program (yıllık 99$) gerekli | Windows ↔ iPhone akışı ancak ikisi bir aradayken test edilebilir |
| 16 | 15 Ekim | Android tamamen Windows'ta geliştirilir ve test edilir (Android Studio). Bluetooth için **gerçek bir Android telefon** gerekli, emülatör yetmez | |
| 17 | 15 Ekim | Repo GitHub'da. iOS CI için macOS runner gerekiyor: açık repoda ücretsiz, özel repoda dakikalar 10 kat sayılıyor | Açık kaynak planıyla uyumlu |

## Çalışma düzeni

| # | Tarih | Karar | Neden |
|---|---|---|---|
| 18 | 15 Ekim | **Üç ayrı iş kolu**: Windows (ana, protokolün sahibi), iPhone, Android | Her biri kendi klasöründe, birbirinin işini ezmeden |
| 19 | 15 Ekim | Git düzeni: Windows oturumu `fenpo` klasöründe `main` dalında. iPhone `..\fenpo-ios` (`ios` dalı), Android `..\fenpo-android` (`android` dalı) worktree'lerinde. Mobil oturumlar her iş bloğunun başında `git merge main` yapar; Buğra kilometre taşlarında dalları `main`'e birleştirir | Aynı klasörde üç oturum birbirinin git index'ine karışır |
| 20 | 15 Ekim | Protokol değişikliği her zaman ayrı bir commit (`protocol: ...`), `protocol/` ve `docs/ARCHITECTURE.md` birlikte. Mobil oturumlar değişiklik gerekirse kendi dallarında yapar ve Buğra'ya söyler; Buğra hemen `main`'e alır | Üç uygulamanın sözleşmesi tek yerde, sapmadan |
| 21 | 15 Ekim | Geçersiz, üç iş kolu başladıktan sonra gerek kalmadı | |
| 22 | 15 Ekim | Windows spike sırası: S1 (S8 ve RSSI dahil), S2, S3, S4'ün Windows tarafı, S5'in Windows tarafı, S7 | Yakınlık kilidi Aşama 1'de ama RSSI kaynağı belirsiz; iOS kilometre taşı 1 (S4) PC'de bir çevre birim istiyor |
| 23 | 15 Ekim | Protokol v1 boşlukları S5 sırasında tek bir `protocol: ...` commit'iyle kapatılır: 6 haneli yedek kodun güvenliği, eşleşme bağlantısının `PairingResult` sonrası akışı, `PairingRequest.certificate_sha256` (PC parmak izini TLS'ten hesaplar), BLE kanalında AES-GCM nonce düzeni ve şifreleme/parçalama sırası, veri bağlantısında `TransferStreamHeader` çerçevesi | Taslakta tanımsız veya güvensiz kalan yerler |
| 24 | 15 Ekim | Cihazdan kaydedilen ham baytlar `captures/` altında kalır ve repoya girmez; repoya sadece metinleri ve numaraları değiştirilmiş fixture'lar girer | Kayıtlar gerçek mesaj ve kişi içeriği taşıyor |
| 25 | 15 Ekim | Repo **açık**, Milvasoft hesabı altında: `https://github.com/Milvasoft/fenpo` | iOS CI'ın macOS dakikaları açık repoda ücretsiz (#17) |
| 26 | 15 Ekim | Apple Developer Program hesabı Milvasoft'un mevcut hesabı | Hesap zaten var |
| 27 | 15 Ekim | Android test telefonu var; Android oturumu cihaza USB üzerinden `adb` ile bağlanır | Bluetooth için gerçek cihaz şart (#16) |
| 28 | 16 Ekim | Aşama 1 eşleşmesi Windows Ayarlar üzerinden: sihirbaz Bluetooth ayarlarını açar, LE kaydının oluşmasını ve ANCS'nin görünmesini bekler. Uygulama içinden eşleşme Aşama 1'de ayrıca denenir | S1: tek eşleşme klasik ve LE kaydını birlikte kuruyor, ANCS ilk keşifte görünüyor |
| 29 | 16 Ekim | Yakınlık kilidi reklam RSSI'si (`BluetoothLEAdvertisementWatcher`) ve bağlantı durumuyla yapılır. Başlangıç kuralı: 5 saniyelik ortalama −80 dBm'in altına iner veya bağlantı koparsa, 30 saniye sonra kilitle; eşik ayarlanabilir | S1: bağ adresiyle gelen reklam RSSI'si masada −50…−55, uzaklaşınca −78…−92 dBm |
| 30 | 16 Ekim | iPhone'un iOS sürümü ve model adı uygulamasız okunamıyor (DIS'te sadece `iPhone14,5` gibi model kimliği var). Model adı eşleme tablosundan çıkarılır; iOS sürümü Fenpo kanalından gelir, `Hello`'ya bunun için alan eklenmesi S5'teki protokol commit'ine (#23) alınır | S1/S8 |
| 31 | 16 Ekim | Tasarımda değişmesi gerekenler (`design/desktop/desktop.html`, Buğra'nın onayıyla): WhatsApp bildirimindeki "iPhone'da aç" düğmesi kalkar (ANCS'de karşılığı yok); cihaz satırındaki iOS sürümü iOS uygulaması yoksa gösterilmez; "Odak modunu eşitle" açıklaması "Fenpo bildirimlerini susturur" olur (RESEARCH §13) | S1 ve RESEARCH ile çelişen metinler |
| 32 | 16 Ekim | MAP (ve PBAP) için OBEX katmanı Fenpo içinde yazılır; MyPhone sadece referans | S2: OBEX istemci ve MNS sunucusu birkaç yüz satır, iPhone'la okuma, bildirim ve gönderme çalıştı |
| 33 | 16 Ekim | Yeni mesajın ilk gösterimi ANCS'den yapılır; MAP sohbet geçmişi, yanıt, gönderme ve okundu işaretleme için kullanılır | S2: MAP olay raporu gönderen ve metin taşımıyor, `GetMessage` bir kez 33 saniye gecikti |
| 34 | 16 Ekim | Aramalar Aşama 2'de yedek yolla yapılır: gelen arama ANCS `IncomingCall` bildiriminden Ada'da gösterilir, "Yanıtla" ve "Reddet" ANCS aksiyonlarıdır, ses iPhone'da kalır. HFP (`PhoneLineTransportDevice`) beklemeye alınır; kararlı Windows 11'de deneme ve Microsoft'a LAF talebi açık konu. Arama servisi kaynaktan bağımsız arayüzün arkasında kurulur. Ada'daki üç düğmeli arama görünümü iki düğmeye iner (tasarım değişikliği, Buğra'nın onayıyla) | S3: bu makinede `RegisterApp` kaydı almıyor, LAF `Unavailable`. Çıkarılmış anahtarla LAF token'ı üretmek kullanılmaz (#6) |
| 35 | 16 Ekim | Fenpo Kamera'nın medya kaynağı MSIX'in içinden kaydedilmez: DLL herkesin okuyabildiği bir klasöre kopyalanıp HKLM'ye kaydedilir. Bunu, özellik ilk açıldığında yönetici onayıyla (UAC) çalışan küçük, imzalı bir yardımcı yapar; kaldırma da aynı yardımcıyla. Ayrıntı Aşama 4'te | S7: paketli COM sınıfını Frame Server görmüyor (`Class not registered`) |
| 36 | 16 Ekim | Windows uygulaması aşamalara bölünmeden baştan sona yapılır. PLAN'daki aşamalar iç sıralama olarak kalır. Menüler gizlenmez: iPhone uygulaması veya henüz olmayan bir şey gerektiren özellik, ne gerektiğini söyleyen bir durum ekranıyla görünür | Buğra'nın isteği |
| 37 | 16 Ekim | Paket kimliği `Milvasoft.Fenpo`, yayıncı görünen adı "Milvasoft". Geliştirme sürümleri kendinden imzalı `CN=Fenpo Development` sertifikasıyla imzalanır; yayın sertifikası ayrıca belirlenir | Buğra'nın onayı |
| 38 | 16 Ekim | Windows oturumu `design/desktop/desktop.html`'i günceller: uygulamasız (Windows Bluetooth) eşleşme sihirbazı eklenir; #31 ve #34'teki düzeltmeler uygulanır | Buğra'nın onayı; uygulama tasarıma birebir uymalı |
| 39 | 16 Ekim | S5 protokol önerisi (1–11) `e185f5d` ile protokole girdi. 6 haneli yedek eşleşme kodu kaldırıldı; QR okunmazsa PC QR'ı yeniden gösterir. Sayı karşılaştırmalı (SAS) yöntem ileride düşünülebilir. PC, ANCS aboneliğini ve MAP bağlantısını telefona `PcStatus` ile bildirir | S5: kısa kod araya giren saldırgana karşı koruma sağlamıyor; iOS oturumunun ayrıntıları; Buğra'nın onayı |
| 40 | 17 Ekim | Fenpo kimsenin Windows ya da Microsoft hesabı şifresini istemez, saklamaz. Bu yüzden telefonla PC kilidini açma (Face ID/parmak izi ile Credential Provider) yok; kod, protokol (`unlock.proto`, CAPABILITY_UNLOCK 17, Envelope 130–139 ayrıldı) ve üç uygulamadaki ayar kaldırıldı. Kabuk için Fenpo modülü de planda yok | Kilitli oturumu açmak hesabın gerçek şifresini gerektiriyor; Buğra: "kimsenin microsoft hesabının şifresini almayalım lütfen. bu özellik için bu required ise bu özelliği kaldır heryerden". Kabuk modülünü de istemedi |
| 41 | 17 Ekim | Windows uygulaması iki yoldan dağıtılır: **Microsoft Store** (Fenpo Kamera dahil gönderilir; paketi Store imzalar) ve **GitHub Releases** (+ winget, kendi kod imzalama sertifikamızla). Store, Fenpo Kamera'nın yönetici onaylı kurulumunu kabul etmezse Fenpo Kamera yalnızca GitHub sürümünde kalır. İki sürüm aynı koddan çıkar; sadece paket kimliği ve imza farklıdır | Store kurulumu ve güncellemeyi kolaylaştırıyor; GitHub her özelliğin her zaman indirilebildiği yer. Fenpo Kamera'nın HKLM kaydı (#35) Store kurallarına takılabilir. Buğra'nın kararı |
| 60 | 28 Aralık | iPhone'da eşleşme, PC onayladığı anda geçerlidir. Bluetooth ve bildirim adımları sonraya bırakılabilir; ana ekran eksik kalanı gösterir | Bir adımda takılan kullanıcı çalışan Wi‑Fi bağlantısını da kaybediyordu |
| 61 | 28 Aralık | iPhone kodun bütün adreslerini aynı anda dener; tek kullanımlık anahtar yalnızca sertifikası tutan ilk bağlantıya, bir kez gönderilir | PC anahtarı ilk istekte harcıyor; sırayla denemek uzun sürüyor ve kodu boşa harcayabiliyordu |
| 62 | 28 Aralık | Bluetooth adı PC'nin adına uymayan aksesuar silinmez: kullanılmaz ve kullanıcıya sorulur. `Hello`'da başka PC kimliği gelirse eskisi gibi kaldırılır | Ad değişmiş ya da kısaltılmış olabilir; kimlik ise kesindir |
| 63 | 28 Aralık | Fenpo öndeyken Wi‑Fi bağlantısını kendisi geri getirir; Bonjour'dan gelen adres ancak sabitlenmiş sertifika ve `Hello` tuttuktan sonra saklanır | Ağ değişince bağlantı Fenpo yeniden açılana kadar gelmiyordu; Bonjour'da herkes istediği kimliği yazabilir |
| 64 | 28 Aralık | Bluetooth eşleşmesi bir tarafta silinmişse iPhone denemeyi bırakır ve ne yapılacağını söyler. Daha önce çalışmış bir PC'de bunun için art arda iki ret gerekir | Sonsuz deneme eşleşme penceresini tekrar tekrar açıyordu; tek ret geçici olabilir |
| 65 | 28 Aralık | Bluetooth kanalının sayaçları kaybolursa sıfırdan başlanmaz, yeniden eşleştirme istenir. İlk açılıştaki anahtar temizliği yalnızca saklama alanı kesin okunabiliyorken yapılır | Aynı anahtarla sayaç sıfırlamak nonce tekrarıdır. Yeniden başlatmadan sonra, kilit açılmadan her okuma boş görünür |
| 66 | 29 Aralık | Yarım kalan aktarımda iPhone'a gelen kısım önbellekte bir saat durur ve tamamı gelmeden Fenpo klasöründe görünmez. Gönderen iPhone ise yeni bayt gitmeden 10 dakika bekler | Yarım dosya klasörde sağlam sanılıyordu; kopan bağlantı bütün aktarımı baştan başlatıyordu |
| 67 | 29 Aralık | iPhone, bilgisayara ulaşamayınca ana ekranda nedenini ve **Şimdi bağlan**'ı gösterir. Bluetooth çalışıyorken yalnızca eksik yerel ağ izni söylenir | "Bağlı değil" tek başına ne yapılacağını söylemiyordu; Bluetooth varken Wi‑Fi'ın olmaması ise çoğu zaman normaldir |
| 68 | 29 Aralık | Kurulumun sonundaki ekran kendiliğinden kapanmaz, neyin çalıştığını ve neyin sonraya kaldığını yazar. Bağlantı denemesi `Ping` ile yapılır | Panoya deneme metni göndermek kullanıcının panosunu silerdi; `Ping`'i bugün yayında olan Windows sürümü de yanıtlıyor |
| 69 | 29 Aralık | iPhone'da fotoğraf yedekleme kapalı gelir, açıldığı andan sonra çekilenleri gönderir ve açıldığı bilgisayara bağlıdır: başka bir bilgisayarla eşleşince kapanır. Yeni arka plan modu eklenmez; Fenpo çalıştığında ya da Bluetooth uyandırdığında ilerler ve ekran bunu açıkça yazar | Fotoğraflar kullanıcı istemeden başka bir bilgisayara gitmemeli; iOS arka planda ne zaman çalışılacağını uygulamaya bırakmıyor |
| 70 | 29 Aralık | PC komutları iPhone'da adlarıyla App Group'ta durur, Kestirmeler'den de seçilir. Çalıştırmak kilidi açık bir iPhone ister; PC'de "önce sor" seçiliyse Kestirmeler de sorar | Kilitli bir telefon bulan kişi bilgisayarda bir şey başlatamamalı; listeyi seçmek için PC'nin o an bağlı olması gerekmemeli |
| 71 | 29 Aralık | iPhone bilgisayarı uyandırırken paketi yalnızca bilgisayarın son IP adresine gönderir; Apple'ın multicast izni istenmez. Ekran, bunun uykudan sonra bir süre işe yaradığını yazar | İzin ayrı başvuru ve gerekçe ister. Yönlendirici adresi unutunca tek adrese giden paket ulaşmaz; kullanıcı bunu hata sanmamalı |
| 72 | 29 Aralık | Hızlı işlem widget'ında yalnızca *Panoyu al* Fenpo'yu açmadan çalışır; panoyu göndermek ve seçiciler uygulamayı açar. Widget sürecinde çalışan bir düğme kısa bir Wi‑Fi bağlantısı kurar, Bluetooth'a dokunmaz; yalnız Bluetooth varken ulaşamadığını söyler | iOS panoyu yalnızca öndeki uygulamaya okutur, seçiciyi widget açamaz. Bluetooth kanalının sayaçları iki süreçten birden kullanılırsa aynı nonce iki kez geçer |
| 73 | 29 Aralık | Sorun raporu telefonda hazırlanır, kullanıcı tamamını görür ve kendisi paylaşır. Adlar, adresler, bağlantılar, dosya yolları, numaralar ve anahtarlar "<address 1>" gibi işaretlerle değişir; rapor İngilizcedir | Fenpo'nun sunucusu yok. Aynı değer aynı numarayı aldığı için iki satırın aynı bilgisayardan söz ettiği yine görülür |
| 74 | 29 Aralık | *Bağlantıyı kes* eşleşmeyi bırakmaz; karar App Group'ta durur, yeniden başlatmada ve uzantılarda da geçerlidir, yalnız *Bağlan* ya da yeni eşleşme kaldırır | Fenpo kendiliğinden bağlanıp bilerek verilen kararı bozmamalı; paylaşım menüsünden gönderen de neden gitmediğini görmeli |
| 75 | 29 Aralık | Yenilikler ana ekranda kapatılabilir bir kart olur, pencere açılmaz; yalnız güncelleyen görür. `WhatsNew.edition` her anlatmaya değer sürümde bir artar, kartın metinleri onunla değişir | Uygulamayı açan kişinin işi bölünmemeli; yeni kuran için hiçbir şey "yeni" değildir |
| 76 | 29 Aralık | Bilgisayara sesle yazmak için ayrı bir düğme ve konuşma tanıma eklenmez; iPhone klavyesinin dikte tuşu kullanılır, ekran bunu söyler | Aynı işi mikrofon ve konuşma tanıma izni istemeden, kullanıcının dil ayarıyla yapıyor; Fenpo'nun sesi hiç görmemesi gizlilik sözümüze de uyuyor |
| 77 | 29 Aralık | Yedeklenemeyen fotoğraf ancak arkasından başka bir fotoğraf gidebildiyse başarısız sayılır; art arda üç hata olursa yedekleme sonraki bağlantıya kadar durur ve hiçbirini saymaz | Bilgisayarın diski doluyken bütün yeni fotoğraflar beşer denemeden sonra kalıcı olarak atlanıyordu |
| 78 | 29 Aralık | Telefonda iptal edilen aktarımı iPhone bir saat hatırlar ve PC yeniden teklif ederse reddeder; bağlantı kesilirken iptaller en çok bir saniye beklenip gönderilir | Bağlantı yokken iptal edilen dosya, bağlantı gelince kendiliğinden yeniden iniyordu |
| 79 | 29 Aralık | PC'den gelen numara bildirimle sorulur, dokununca `tel:` açılır; `*` ve `#` içeren kod açılmaz, bildirim bunu söyler | iOS uygulamaların bu kodları çevirmesine izin vermiyor; numara kullanıcı görmeden aranmasın |
| 80 | 29 Aralık | Kamera ışığı telefondan ve PC'den açılır; her başlangıçta ve kamera değişince kapalıdır. PC'nin sürgüsünden gelen küçük yakınlaştırma adımları yeni anahtar kare istemez | Beklenmedik ışık yanmasın; her adımda anahtar kare görüntüyü bozardı |
| 81 | 29 Aralık | Yedeklemede üst üste iki hatadan sonraki son deneme, daha önce hiç başarısız olmamış bir fotoğrafa verilir; bilgisayarda zaten olan fotoğraf başarı sayılmaz (77’ye ek) | En eski üç fotoğraf hiç gönderilemiyorsa her tur onlarla bitiyor, yeniler yedeklenmiyordu |
| 82 | 29 Aralık | PC'nin istediği fotoğrafı iOS'un kamera ekranı, belgeyi iOS'un belge tarayıcısı çeker. Fenpo öndeyken hemen açılır, arkadayken bildirimle; istek 10 dakikada açılmazsa düşer. iPhone web kamerasıyken istek reddedilir | iOS kamerayı yalnız öndeki uygulamaya verir; hazır ekranlar köşe bulmayı ve düzleştirmeyi zaten yapıyor |
| 83 | 29 Aralık | Kullanıcı ana ekrandaki kısayolları ve son aktarılanları sıralar, istemediğini gizler (Ayarlar › Ana ekran). Bilgisayar kartı ve uyarılar hep üstte kalır; Yenilikler kartı da bu yüzden kısayolların üstüne geçti. Gizlemek özelliği kapatmaz | Android'le aynı düzen; kullanıcıyı bekleyen şey gizlenmesin |
| 84 | 29 Aralık | Görünüm tasarım dosyasından ayrıldı: ekranların arkasında renk geçişi, ince çerçeveli kartlar, ışıklı simge kutucukları; başlığın arkası yalnız kaydırınca belirir. Kartlar ilk açılışta sırayla gelir, basılan düğme küçülür, taşınan satır kayar. Hareketi Azalt açıksa hareket olmaz. Sekme çubuğu iOS’un kendisi kalır | Sena’nın isteği; Windows (70) ve Android ile aynı görünüm. Sekme çubuğunu iOS 26 zaten cam yapıyor |

## Açık konular

- Android'in en düşük sürümü: Android oturumu ilk aşamada güncel dağılım verisiyle önerir, Buğra onaylar
