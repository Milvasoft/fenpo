# Android Araştırması ve Teknoloji Kararları (16 Ekim 2026)

Fenpo for Android'in fizibilitesi, teknoloji seçimleri ve kod düzeni. Biçim [RESEARCH.md](RESEARCH.md) ile aynı: her başlıkta bir karar, en önemli bilgiler ve kaynaklar. "Cihazda doğrulanacak" yazan yerler gerçek telefonla denenmeden kesinleşmiyor (bkz. [§21](#21-cihazda-doğrulanacaklar)). Kesin olanlar zaten belli: Kotlin, Jetpack Compose, Material 3, Gradle Kotlin DSL, ortak protokol (DECISIONS #10, #11).

Kısaca: Android, iPhone'dan daha çok şeye izin veriyor (bildirimlere yazılı yanıt, arka planda dosya alma, PC'den panoya kendiliğinden yazma, ekranı PC'den kontrol), ama karşılığında her özellik ayrı bir izin, bir kısmı da Ayarlar'da gizli bir anahtar istiyor. Uygulamanın bel kemiği **CompanionDeviceManager ilişkisi + `connectedDevice` ön plan servisi**.

## 1. Cihaz ilişkilendirme: CompanionDeviceManager
**Karar: PC, profilsiz ve tek cihazlı bir CDM BLE ilişkisiyle kaydedilir. PC'nin yaklaşması CDM varlık olaylarıyla izlenir. Windows'un reklam adresinin dönüp dönmediği cihazda doğrulanacak (A1).**
- Akış: `AssociationRequest` + `BluetoothLeDeviceFilter` (PC'nin `PairingResult.ble_service_uuid`'si) + `setSingleDevice(true)` → `associate(request, executor, callback)` (API 33) → `onAssociationPending` sistem penceresini açar → `onAssociationCreated(AssociationInfo)`. Her ilişkide kullanıcı onayı çıkar; bunu atlayan `setSelfManaged` ve `REQUEST_COMPANION_SELF_MANAGED` sistem uygulamalarına ayrılmış.
- CDM taraması `ACCESS_FINE_LOCATION` istemez ama Konum Servisleri açık olmalı. Manifestte `uses-feature android.software.companion_device_setup`.
- **Profil yok.** `DEVICE_PROFILE_COMPUTER` (API 33) tam bizim senaryo ama `REQUEST_COMPANION_PROFILE_COMPUTER` `signature|privileged`, üçüncü taraf alamaz. `WATCH` profilini PC için kullanmak yanlış beyan olur.
- İlişki varken geçerli olan `normal` izinler: `REQUEST_COMPANION_START_FOREGROUND_SERVICES_FROM_BACKGROUND` (Google'ın önerdiği dar izin), `REQUEST_COMPANION_RUN_IN_BACKGROUND` (pil optimizasyonundan muafiyet), `REQUEST_COMPANION_USE_DATA_IN_BACKGROUND`, `REQUEST_OBSERVE_COMPANION_DEVICE_PRESENCE`. `BLUETOOTH_CONNECT`/`SCAN` ayrıca çalışma zamanında istenir.
- **Varlık:** API 33–35'te `startObservingDevicePresence(String)` + `CompanionDeviceService.onDeviceAppeared(AssociationInfo)`; API 36+'da `ObservingDevicePresenceRequest.setAssociationId` + `onDevicePresenceEvent(DevicePresenceEvent)` (`EVENT_BLE_APPEARED/DISAPPEARED`, `ASSOCIATION_REMOVED`). Uygulama çalışmıyorken de sistem servisi bağlar ve süreci korur. `setUuid()` sadece klasik Bluetooth ve sistem izniyle çalışıyor, bize uymuyor. Wi‑Fi cihazlarında varlık yok.
- **Risk:** Varlık, cihazın adresi taranarak bulunuyor; adres dönüyorsa Google bağ (bond) öneriyor. Windows `GattServiceProvider` reklamını hangi adresle yapıyor, bağdan sonra Android onu çözüyor mu: cihazda doğrulanacak (A1). Olmazsa yedek yol: servis UUID filtreli, `PendingIntent`'li arka plan taraması (§4).
- API 37 yenilikleri (`enableSystemDataSyncForTypes`, `FLAG_TASK_CONTINUITY`, `requestDeviceTrustPairing`) `DELIVER_COMPANION_MESSAGES` gibi izinlere bağlı; üçüncü tarafa açık olup olmadıkları belirsiz, Aşama A'da kullanılmıyor.

Kaynaklar: [Companion device pairing](https://developer.android.com/develop/connectivity/bluetooth/companion-device-pairing), [CompanionDeviceManager](https://developer.android.com/reference/android/companion/CompanionDeviceManager), [ObservingDevicePresenceRequest.Builder](https://developer.android.com/reference/android/companion/ObservingDevicePresenceRequest.Builder), [CompanionDeviceService](https://developer.android.com/reference/android/companion/CompanionDeviceService), [DevicePresenceEvent](https://developer.android.com/reference/android/companion/DevicePresenceEvent), [AssociationRequest](https://developer.android.com/reference/android/companion/AssociationRequest), [Manifest.permission](https://developer.android.com/reference/android/Manifest.permission), [AOSP AndroidManifest.xml](https://android.googlesource.com/platform/frameworks/base/+/refs/heads/main/core/res/AndroidManifest.xml)

## 2. Arka planda ayakta kalma: ön plan servisi ve sürüm kuralları
**Karar: Eşleşmiş bir PC olduğu sürece tek bir `connectedDevice` ön plan servisi çalışır; BLE bağlantısı ve TLS kontrol bağlantısı bu serviste yaşar. Servis her fırsatta başlar, sadece PC unutulunca ya da CDM ilişkisi kaldırılınca durur. Samsung ve Xiaomi için kurulumda ek bir pil adımı var.**
- **Değişen karar (Aralık 2026):** Önceden servis CDM varlık olayıyla başlıyor, "kayboldu" gelince duruyordu. "Kayboldu" sadece Android'in PC'nin BLE reklamını bir süre duymadığını söyler; PC o sırada Wi‑Fi'de olabilir ve çalışan bağlantı kapanıyordu. Artık yalnızca bir ipucu: Bluetooth bağlı değilse onun denemeleri seyrekleşir, Wi‑Fi'ye dokunulmaz.
- **Başlatan olaylar** (`ConnectionPolicy`, tablo testli): uygulama öne gelince, Wi‑Fi eşleşmesi bitince (Bluetooth adımı yarım kalsa da), telefon açılınca (`BOOT_COMPLETED`), uygulama güncellenince, PC görününce. Servis zaten çalışıyorsa bekleme kısalır ve hemen denenir.
- **Bağlantılar servisten ayrı** (`PcConnection`): saklı eşleşmeyi izler. Yeniden eşleşince eski anahtarlı bağlantılar biter, yenileri başlar; Bluetooth adresi sonradan gelince Wi‑Fi kopmadan eklenir. BLE sayaçları ait oldukları eşleşmeyle yazılır, eski bir bağlantının geç yazması yok sayılır.
- **"Yakındaki cihazlar" izni yoksa** servis bu manifestle başlayamaz (aşağıdaki ön koşul). Bağlantı uygulama açıkken servissiz çalışır, ana ekran nedenini söyler. Android 17'de aynı izin grubu yerel ağı da kapattığı için (§3) Wi‑Fi de çalışmayabilir. `CHANGE_NETWORK_STATE` (normal izin) bildirilirse ön koşul Bluetooth izni olmadan da sağlanır; denenmedi, açık seçenek.
- **Sessiz kip:** 15 dakika hiçbir yol yoksa denemeler 15 dakikada bire iner. Ağ değişikliği, PC'nin görünmesi, ekranın açılması ve uygulamanın açılması hemen denetir.
- **Reddedilen başlatma:** `startForegroundService` ve `startForeground` `ForegroundServiceStartNotAllowedException` ile `SecurityException` atabilir; ikisi de yakalanır, uygulama açıksa bağlantı servissiz çalışır, değilse sonraki olay yeniden dener. İzin, servis istenmeden önce sorulur: istenip ön plana geçemeyen servis uygulamayı çökertir.
- **Kullanıcının kestiği bağlantı (Aralık 2026):** PC sekmesindeki "Bağlantıyı kes" ya da "PC bağlantısı" kutucuğu `connectionPaused`'ı saklar; servis durur. Telefon açılınca, PC görününce, uygulama açılınca da başlamaz; yalnızca "Şimdi bağlan", kutucuk, widget'taki "Panoyu al" ya da yeni eşleşme kaldırır.
- **`Hello` ayarları izler:** Ayarlar'daki bir anahtar telefonun sunduğu yetenekleri değiştirirse iki yol yeni `Hello` ile yeniden kurulur. Önceden `Hello` servis başlarken bir kez yapılıyordu, PC değişikliği servis yeniden başlayana kadar öğrenmiyordu.
- `connectedDevice` (API 34+ zorunlu tür): `FOREGROUND_SERVICE_CONNECTED_DEVICE` + ön koşul izinlerinden biri (`BLUETOOTH_CONNECT`, `CHANGE_NETWORK_STATE` vb.). Bu türde süre sınırı yok. Google'ın kendi belgesi bu tür için CDM varlık API'sini öneriyor.
- Arka plandan FGS başlatma (API 31+) yasak; istisnalar arasında CDM ilişkisi + `REQUEST_COMPANION_START_FOREGROUND_SERVICES_FROM_BACKGROUND` ve pil optimizasyonu muafiyeti var. `BOOT_COMPLETED`'tan `connectedDevice` başlatılabiliyor (Android 15 yasağı dataSync, camera, mediaProjection vb. için). `MY_PACKAGE_REPLACED` de istisna. `BOOT_COMPLETED` ilk kilit açmadan sonra gelir. **Emin olunmayan:** sistemin öldürdüğü servisi `START_STICKY` ile yeniden başlatmasının ön plana izin verip vermediği, Xiaomi gibi üreticilerin açılış yayınını "Otomatik başlatma" kapalıyken iletip iletmediği (§21, B1 ve B2).
- `dataSync` kullanılmaz: Android 15'ten beri 24 saatte 6 saat sınırı var.
- Android 16: iş (job) kotaları ön plan servisiyle eş zamanlı çalışan işlere de uygulanıyor; uzun iş WorkManager'a verilmez. Android 17: RAM tabanlı bellek sınırları, arka planda ses için görünürken başlatılmış FGS, `IntentSender` için BAL kısıtı. Yeni bir FGS süre sınırı yok.
- Sürekli bildirim zorunlu. Tasarımda onu işe yarar kılıyoruz: bağlantı durumu + "Panoyu gönder" ve "PC'yi kilitle" eylemleri (`design/android/android.html`).
- **OEM'ler:** CDM'nin OEM'e özel uygulama öldürücülere karşı koruduğuna dair kaynak yok. Samsung kullanılmayan uygulamaları uyutuyor ve güncellemeden sonra listelere geri ekleyebiliyor; Xiaomi'de Autostart ve "Kısıtlama yok" gerekiyor. İzinler ekranında üreticiye göre bir adım ("Uyumayan uygulamalar", "Otomatik başlatma") gösterilir. Samsung ve Xiaomi'de gün boyu bağlantı cihazda denenecek (A2).

Kaynaklar: [FGS türleri](https://developer.android.com/develop/background-work/services/fgs/service-types), [Arka plandan FGS başlatma](https://developer.android.com/develop/background-work/services/fgs/restrictions-bg-start), [Android 15 davranış değişiklikleri](https://developer.android.com/about/versions/15/behavior-changes-15), [Android 16](https://developer.android.com/about/versions/16/behavior-changes-all), [Android 17](https://developer.android.com/about/versions/17/behavior-changes-all), [dontkillmyapp: Samsung](https://dontkillmyapp.com/samsung), [dontkillmyapp: Xiaomi](https://dontkillmyapp.com/xiaomi)

## 3. Yerel ağ izni (Android 17)
**Karar: `ACCESS_LOCAL_NETWORK` bildirilir. Bluetooth izinleriyle aynı "Yakındaki cihazlar" grubunda olduğu için kullanıcıya ayrıca sorulmuyor. İzin yoksa TLS bağlantısı zaman aşımına düşer; bu hata "Yerel ağ izni kapalı" diye gösterilir.**
- Android 16'da isteğe bağlıydı. Android 17'de targetSdk 37 olan uygulamalar için yerel ağ varsayılan olarak kapalı: giden ve gelen TCP, UDP, mDNS ve `NsdManager` kapsamda. `ACCESS_LOCAL_NETWORK` API 37, `dangerous`.
- targetSdk 37 öncesi uygulamalar `INTERNET` ile geçici örtük izin alıyor. Android 16'da önceden denemek için: `adb shell am compat enable RESTRICT_LOCAL_NETWORK com.fenpo.android`.
- Android 17'de targetSdk 37 ile Certificate Transparency varsayılan açık; kendi `TrustManager`'ımızı kullanan bağlantılarda uygulanmıyor (§13).

Kaynaklar: [Local network permission](https://developer.android.com/privacy-and-security/local-network-permission), [Android 17 davranış değişiklikleri](https://developer.android.com/about/versions/17/behavior-changes-17)

## 4. BLE kanalı: Windows `GattServiceProvider`'a merkez olarak bağlanma
**Karar: Çalışıyor; cihazda doğrulanacak (A1, A2). İlk bağlantı ön planda doğrudan (`autoConnect=false`, `TRANSPORT_LE`), bağ kurulduktan sonra bağlantı servisi `autoConnect=true` ile tutar. Bağ, şifreli `rx`/`tx` karakteristiğine erişimle tetiklenir. Yakınlık için RSSI'yi telefon ölçüp kanaldan gönderir.**
- `autoConnect=false` doğrudan bağlanır, kopunca yeniden denemez; `true` cihaz görününce bağlanır ve kopmadan sonra kendisi dener, ama süreç ölünce bağlantı da gider. Bu yüzden bağlantı `connectedDevice` servisinde yaşar (§2).
- API 37'de yeni `connectGatt(BluetoothGattConnectionSettings, Executor, Callback)`: `setAutoConnectEnabled`, `setTransport`, `setAutomaticMtuEnabled` (varsayılan açık), `setRssiThresholdDbm`. Eski dört parametreli `connectGatt` 37'de kullanımdan kalktı; 33–36 için o kullanılır.
- **MTU:** Android 14'ten beri ilk `requestMtu` her zaman 517 ister, sonrakileri yok sayar; sonuç min(517, Windows'un MTU'su). Parça boyutu `onMtuChanged`'den (MTU − 3). Windows tarafı `tx` bildiriminde istemci başına `MaxNotificationSize`'a bakmalı.
- API 33 GATT API'leri: `writeCharacteristic(ch, value, writeType)` ve `writeDescriptor` `int` durum kodu döndürüyor (`ERROR_GATT_WRITE_REQUEST_BUSY`), `onCharacteristicChanged` değeri parametre olarak veriyor. Bildirim için CCCD'ye (0x2902) yazmak şart. Bütün GATT işlemleri tek kuyrukta sıralı (S1'deki Control Point dersiyle aynı).
- **Bağ:** Şifreli karakteristiğe ilk erişim `INSUFFICIENT_AUTHENTICATION` ile düşer, Android eşleşmeyi başlatır ve işlemi tekrarlar. `BOND_BONDING` sürerken keşif yapılmaz. `createBond()` sadece yedek; API 37'de `createBond(transport)` ve `getBondStatus(transport)` ile LE ve klasik bağ ayrı sorgulanabiliyor.
- İzinler: `BLUETOOTH_SCAN` (`neverForLocation`), `BLUETOOTH_CONNECT`. Konum izni sadece API 30 ve altında gerekirdi; minSdk 33'te hiç istenmez.
- **Bilinen sorunlar:** 133 hatası (her denemede `close()`, tarama ile bağlanmayı aynı anda yapmamak), `onServiceChanged` (API 31) gelince yeniden keşif. Windows'ta Ayarlar'dan önceden eşleşmiş telefonla GATT bağlantısında eşleşme çakışması bir Intel adaptörde raporlanmış; S4'te birden fazla adaptörle denenmeli.
- **Yedek uyanma yolu:** `BluetoothLeScanner.startScan(filters, settings, PendingIntent)` süreç ölüyken de uyandırıyor; filtre servis UUID'siyle kurulur (dönen adres filtresi `BLUETOOTH_PRIVILEGED` istiyor). PendingIntent'ten FGS başlatmak CDM ilişkisinin FGS istisnasıyla mümkün.
- **Yakınlık kilidi:** DECISIONS #29'daki yol (PC'nin telefonun reklamını dinlemesi) Android'de zayıf: telefon kendiliğinden reklam yapmıyor; Fenpo servisten reklam yapabilir ama adres türünü seçemiyor ve Windows'un bu adresi bağ adresine çözüp çözmediği belirsiz. Öneri: telefon bağlı GATT bağlantısında `readRemoteRssi()` ile ölçer, 5 saniyelik ortalamayı kanaldan gönderir; kural aynı (−80 dBm veya kopma, 30 saniye). Protokolde alan gerekiyor (§20).

Kaynaklar: [BluetoothGatt](https://developer.android.com/reference/android/bluetooth/BluetoothGatt), [BluetoothGattCallback](https://developer.android.com/reference/android/bluetooth/BluetoothGattCallback), [BluetoothGattConnectionSettings.Builder](https://developer.android.com/reference/android/bluetooth/BluetoothGattConnectionSettings.Builder), [BluetoothDevice](https://developer.android.com/reference/android/bluetooth/BluetoothDevice), [BluetoothLeScanner](https://developer.android.com/reference/android/bluetooth/le/BluetoothLeScanner), [Arka planda BLE](https://developer.android.com/develop/connectivity/bluetooth/ble/background), [Bluetooth izinleri](https://developer.android.com/develop/connectivity/bluetooth/bt-permissions), [Android 14 davranış değişiklikleri](https://developer.android.com/about/versions/14/behavior-changes-all), [Windows GATT sunucusu](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/gatt-server), [Microsoft Q&A 848196](https://learn.microsoft.com/en-us/answers/questions/848196/(ble)-gatt-connection-failed-while-doing-ble-pair), [AOSP le_advertising_manager.cc](https://android.googlesource.com/platform/packages/modules/Bluetooth/+/refs/heads/main/system/gd/hci/le_advertising_manager.cc), [van Welie: Making Android BLE work](https://habr.com/ru/post/539740)

## 5. Klasik Bluetooth: HFP, PBAP, MAP
**Karar: Windows'taki MAP, PBAP ve HFP istemci kodu Android'de de kullanılır. HFP ve PBAP standart; MAP üreticiye bağlı, telefon sunmuyorsa SMS Fenpo kanalından gelir (`CAPABILITY_MESSAGES`). Eşleşme Android uygulamasından başlar; klasik bağ LE bağından türetilmezse uygulama ayrıca kurar. Cihazda doğrulanacak (A4).**
- AOSP'de profiller derleme zamanında açılıyor (`bluetooth.profile.map.server.enabled`, `pbap.server.enabled`, `hfp.ag.enabled`); **MAP sunucusu varsayılan olarak kapalı**, açmak üreticiye kalmış. Pixel 6 ve 8 cihaz ağaçlarında üçü de açık. Samsung'un kendi yığını var, MAP desteği resmi olarak belgelenmemiş; Sony M4 Aqua'da MAP yok. Test telefonunda: `adb shell getprop bluetooth.profile.map.server.enabled` ve Windows'tan SDP sorgusu.
- AOSP MAP MSE: MAS 1.4, SMS ve MMS, bildirim (MNS), listeleme ve `pushMessage` (SmsManager ile gönderiyor). iPhone'dan farkı: gönderme gerçekten çalışıyor olmalı. RCS sohbetleri SMS sağlayıcısında olmadığı için MAP'te de görünmez (§7).
- PBAP rehberi ve **arama geçmişini** sunuyor. Android eşleşme penceresindeki "Kişilere ve arama geçmişine erişime izin ver" kutusu buna izin veriyor; sonradan sorulursa ayrı bir pencere çıkıyor. Bu yüzden Fenpo `READ_CALL_LOG` istemiyor. MAP için de ilk bağlantıda "Mesajlara erişim" penceresi çıkıyor.
- HFP: `PhoneLineTransportDevice` herhangi bir Bluetooth HFP AG ile çalışmalı; Phone Link'in Android aramaları da Bluetooth üzerinden. Phone Link Android'de mesajları MAP ile değil kendi uygulamasıyla alıyor: MAP'in güvenilmezliğinin bir işareti.
- **Eşleşme akışı:** QR ve TLS → CDM ilişkisi → şifreli karakteristik ile LE Secure Connections bağı. AOSP, iki taraf da isterse LE anahtarından klasik anahtarı türetiyor (CTKD). Windows'un CTKD davranışı belgelenmemiş. Klasik bağ oluşmadıysa Fenpo, PC'nin klasik adresine `createBond(TRANSPORT_BREDR)` (API 37; öncesinde `createBond()`) çağırır. Windows Ayarlar'dan eşleşme son çare. Pixel ve Samsung'da kaç pencere çıktığı A4'te sayılacak.

Kaynaklar: [AOSP Bluetooth: MAP, PBAP, Config](https://android.googlesource.com/platform/packages/modules/Bluetooth/+/refs/heads/main/android/app/src/com/android/bluetooth/), [AOSP smp_act.cc (CTKD)](https://android.googlesource.com/platform/packages/modules/Bluetooth/+/refs/heads/main/system/stack/smp/smp_act.cc), [Pixel 8 device.mk](https://android.googlesource.com/device/google/zuma/+/refs/heads/main/device.mk), [Pixel 6 device.mk](https://android.googlesource.com/device/google/gs101/+/refs/heads/main/device.mk), [PhoneLineTransportDevice](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.calls.phonelinetransportdevice), [Phone Link aramaları](https://support.microsoft.com/en-us/topic/make-and-receive-phone-calls-from-your-pc-21564230-abf6-f2bb-c7b7-1b15570662f5), [Phone Link sorun giderme](https://support.microsoft.com/en-us/windows/apps/phonelink/troubleshooting-the-phone-link)

## 6. Bildirim aynalama: NotificationListenerService ve yazılı yanıt
**Karar: Çalışıyor, iPhone'un yapamadığı yazılı yanıt dahil. Tek kullanımlık kod içeren bildirimlerin içeriği büyük ihtimalle Fenpo'ya gelmeyecek; arayüz bunu açıkça söylüyor.**
- İzin: CDM ilişkisinden sonra `CompanionDeviceManager.requestNotificationAccess(ComponentName)`; olmazsa `ACTION_NOTIFICATION_LISTENER_DETAIL_SETTINGS` (API 30) ile doğrudan Fenpo'nun anahtarı açılır. Kontrol `NotificationManager.isNotificationListenerAccessGranted()`.
- **Kısıtlanmış ayarlar:** Android 13'ten beri mağaza dışından (APK) kurulan uygulamalarda bildirim erişimi ve erişilebilirlik kilitli; Android 15'te liste genişledi. Kullanıcı önce "Kısıtlanmış ayar" uyarısını görür, sonra Ayarlar > Uygulamalar > Fenpo > ⋮ > "Kısıtlanmış ayarlara izin ver" ve kilit doğrulaması. CDM bunu aşmıyor (belge: "Side-loaded apps must allow restricted settings before requesting notification access"). Play ve F-Droid istemcisi gibi oturum tabanlı kurulum yapan mağazalardan kurulanlar muaf. Tasarımdaki İzinler ekranı bu adımı anlatıyor.
- İçerik: `extras` içinden `EXTRA_TITLE`, `EXTRA_TEXT`, `EXTRA_BIG_TEXT`, `MessagingStyle` (`NotificationCompat.MessagingStyle.extractMessagingStyleFromNotification`), simgeler `getSmallIcon`/`getLargeIcon`, uygulama adı ve simgesi `PackageManager`'dan. Kapatma `cancelNotification(key)`; süregelen bildirimler kapatılamaz.
- **Yanıt:** Bildirimdeki `RemoteInput`'lu eylem bulunur, `RemoteInput.addResultsToIntent` ile doldurulur, `actionIntent.send(context, 0, intent)`. Bu intent'ler çoğunlukla broadcast veya servis; BAL kısıtları sadece aktivite başlatanlara uygulanıyor. Ama PC'den "telefonda aç" (`contentIntent`) telefon arka plandayken büyük ihtimalle engellenir (API 34+ BAL, Android 17'de `IntentSender` de). Bu düğme Android'de sunulmaz.
- **Tek kullanımlık kodlar (Android 15+):** Güvenilmeyen dinleyiciler OTP algılanan bildirimin sansürlü halini alıyor. Belge "companion device manager associations are exempt" diyor; ama basın ve izin tanımı muafiyetin `RECEIVE_SENSITIVE_NOTIFICATIONS` iznine bağlı olduğunu, bu iznin de üretici imzalı, varsayılan başlatıcı veya saat ve bilgisayar profilli eşlik uygulamalarına verildiğini gösteriyor. Fenpo bilgisayar profilini alamadığı için **muaf olmadığını varsayıyoruz**; profilsiz ilişkiyle cihazda denenecek (A5).
- Play: bildirim dinleyiciye özel beyan formu yok; genel hassas veri kuralları (belirgin açıklama, gizlilik politikası).

- **Kurallar (Aralık 2026):** Uygulama başına "Metni gizle" ve "Sessiz saatlerde de göster", bir de tek bir sessiz saat aralığı (varsayılan kapalı, 23:00–07:00). Gizli metinde PC'ye uygulama adı ve "Yeni bildirim" gider; düğmeler ve görsel de gitmez, çünkü düğme adı kodu taşıyabilir. `content_hidden` kullanılmaz: PC o zaman telefonun kilidini açmayı öneriyor. Sessiz saatlerde `silent` ile birlikte `pre_existing` da gönderilir: Windows'un Aralık 2026'dan önceki sürümleri `silent`'a bakmıyor, `pre_existing` geleni ise göstermeden listeye ekliyor.
- **Bildirimdeki resim (Aralık 2026):** `EXTRA_PICTURE`, `EXTRA_PICTURE_ICON` ya da sohbetin son mesajı resimse o, JPEG olarak `picture_jpeg`'e girer (en uzun kenar 720, kalite 80, en çok 200 KB). Yalnız Wi‑Fi'de; metni gizlenen uygulamanın resmi de gitmez. Resmi başka uygulamanın sağlayıcısı verdiği için 3 saniye beklenir, gelmezse bildirim resimsiz gider. Fenpo'nun kendi dosyasını ya da `file:` yolunu gösteren adres okunmaz.
- **Gönderilemeyen yanıt:** PC yalnızca yanıtın telefona ulaştığını bilir ve ulaşmayanı kendisi saklar. Telefona ulaşıp bildirimi kalmamış olan yanıt telefonda bir bildirimde durur: "Kopyala", dokununca uygulama açılır.

Kaynaklar: [NotificationListenerService](https://developer.android.com/reference/android/service/notification/NotificationListenerService), [RemoteInput](https://developer.android.com/reference/android/app/RemoteInput), [Settings](https://developer.android.com/reference/android/provider/Settings), [Arka planda aktivite başlatma](https://developer.android.com/guide/components/activities/background-starts), [Android 15 (OTP sansürü)](https://developer.android.com/about/versions/15/behavior-changes-all), [Kısıtlanmış ayarlar](https://support.google.com/android/answer/12623953), [Android Authority: hassas bildirimler](https://www.androidauthority.com/android-15-sensitive-notifications-3416414), [Android Authority: Phone Link](https://www.androidauthority.com/phone-link-sensitive-notifications-fix-3540158)

## 7. SMS ve arama geçmişi, Play politikası
**Karar: SMS önce klasik Bluetooth MAP ile denenir (§5); MAP'i olmayan telefonda Fenpo kanalıyla gelir (`CAPABILITY_MESSAGES`). Play'de "Cross-device synchronization or transfer of SMS or calls" istisnasıyla başvurulur. Arama geçmişi için izin istenmez, PBAP ile gelir. RCS yok.**
- Play, SMS ve arama kaydı izinlerini varsayılan işleyici olmayan uygulamalara sadece istisnalarla veriyor; istisnalar incelemeye bağlı ve "başka yol yoksa". **Cross-device sync:** `READ_SMS`, `RECEIVE_SMS`, `RECEIVE_MMS`, `RECEIVE_WAP_PUSH`, `SEND_SMS`, `READ_CALL_LOG` (`WRITE_*` yok). Permissions Declaration Form zorunlu.
- **Android 17, targetSdk 37:** OTP içeren SMS'ler diğer uygulamalara 3 saat gecikmeli görünüyor ("connected device companion apps" muaf, nasıl belirlendiği belgede yok). Yani PC'de doğrulama kodu SMS'i büyük ihtimalle görünmez; bildirimdeki OTP sansürüyle aynı sonuç.
- **RCS:** SMS/MMS sağlayıcısında yok; Samsung ve Google RCS'yi üçüncü taraflara kapatıyor. Phone Link da RCS göstermiyor. Mesajlar ekranında "RCS sohbetleri burada görünmez, telefondan yanıtla" denir.
- F-Droid ve GitHub sürümünde bu kısıt yok; Play sürümünde SMS özelliği beyan onaylanana kadar kapalı tutulabilir (§19).

Kaynaklar: [Play: SMS ve Call Log izinleri](https://support.google.com/googleplay/android-developer/answer/10208820), [Play: istisnalar](https://support.google.com/googleplay/android-developer/answer/16585319), [Android 17](https://developer.android.com/about/versions/17/behavior-changes-17), [Samsung: Phone Link mesajları](https://www.samsung.com/us/support/answer/ANS10001476/)

## 8. Pano
**Karar: PC → telefon kendiliğinden (arka planda `setPrimaryClip` çalışıyor). Telefon → PC tek dokunuş: Hızlı Ayarlar kutucuğu, sürekli bildirimdeki "Panoyu gönder" ve paylaşım menüsü. Üçü de odak alan küçük, şeffaf bir aktivite açıp panoyu orada okur.**
- Android 10+: panoyu sadece varsayılan klavye veya odaktaki uygulama okuyabilir. Android 12: okumada "Fenpo panodan yapıştırdı" bildirimi çıkar. Android 13: kopyalamada sistem önizlemesi; hassas içerik `ClipDescription.EXTRA_IS_SENSITIVE` ile işaretlenir. PC'den gelen şifre için de uygulanır (Windows panosundaki "geçmişe ekleme" işaretinden gelir; protokolde alan gerekiyor, §20).
- Yazmada belgelenmiş bir arka plan kısıtı yok; KDE Connect aynı yolu kullanıyor.
- `TileService.startActivityAndCollapse(Intent)` API 34'te kaldırıldı, `PendingIntent` sürümü kullanılır. Kutucuk kendi başına odak almadığı için okuyamaz, aktivite şart.
- iPhone'dan farkı: "PC'den yapıştır" ayrı bir iş değil, panoya zaten gelmiş oluyor. Ana ekrandaki kutu son gelen içeriği gösterir.

- **PC yokken kopyalanan (Aralık 2026):** En yeni kopya bellekte 5 dakika bekler, PC bağlanınca gider. Bluetooth'a sığmayan Wi‑Fi'yi bekler; kopya ancak gittikten sonra silinir. Hassas işaretli kopya beklemez, diske hiçbir şey yazılmaz.

Kaynaklar: [Android 10 gizlilik](https://developer.android.com/about/versions/10/privacy/changes), [Kopyala ve yapıştır](https://developer.android.com/develop/ui/views/touch-and-input/copy-paste), [ClipboardManager](https://developer.android.com/reference/android/content/ClipboardManager), [TileService](https://developer.android.com/reference/android/service/quicksettings/TileService), [KDE Connect MR 145](https://invent.kde.org/network/kdeconnect-android/-/merge_requests/145)

## 9. Paylaşım hedefi ve arka planda dosya alma
**Karar: Her eşleşmiş PC bir doğrudan paylaşım kısayolu olur ("BUGRA-PC"). Ayrıca iki paylaşım hedefi: "PC'ye gönder" ve "PC'de aç". Dosya alma bağlantı servisinin içinde yapılır, dosya izinsiz olarak `MediaStore.Downloads/Fenpo`'ya yazılır.**
- Doğrudan paylaşım API 30'dan beri sadece Sharing Shortcuts ile: `shortcuts.xml` içinde `<share-target>`, `ShortcutManagerCompat.pushDynamicShortcut`, `setLongLived(true)`, `setCategories`. Seçim `EXTRA_SHORTCUT_ID` ile gelir; hedef doğrudan gönderir, arada seçim ekranı olmaz.
- Gönderim ve alma `connectedDevice` servisinin içinde; `dataSync`'in 6 saat sınırına ve `BOOT_COMPLETED` yasağına takılmaz.
- `MediaStore.Downloads` (API 29) uygulamanın kendi eklediği dosyalar için izin istemiyor (`IS_PENDING` deseni).
- İlerleme: API 36+ `Notification.ProgressStyle`, altında standart ilerleme çubuğu. Kullanıcının başlattığı aktarımlarda Live Update (durum çubuğu çipi) istenir: `setRequestPromotedOngoing`, `POST_PROMOTED_NOTIFICATIONS` (36.1), kısa metin `setShortCriticalText`. Tasarımdaki "%64" çipi bu.

- **Yarım kalan aktarım (Aralık 2026):** protokoldeki `resume_from` ile iki yönde de sürer (`TransferResume`, `Download`, `OutgoingFile`); dosya değiştiyse, telefondaki yarım dosya silindiyse ya da boyu tutmuyorsa baştan başlar. Bütün baytlar gelince aktarım bitmiştir; PC "tamam" haberini alamazsa yeniden önerir, telefon hemen "hepsi bende" der. Telefonun depolamasından gelen hata bağlantı kopması sayılmaz, PC'ye hemen "başarısız" gider.
- **İptal ve ayrılma (Aralık 2026):** *Bağlantıyı kes* ve *PC'yi kaldır*, süren ve bekleyen aktarımların hepsini iptal eder ve kanal kapanmadan PC'ye söyler (en çok 1 sn). PC bunu duymadıysa yeniden önerdiğinde reddedilir; aktarım geçmişi bir saat boyunca, Fenpo yeniden başlasa da bunu bilir. Servisi Android kapatırsa bekleme bildirimi biter, gelen baytlar bir saat kalır.
- **Kesme (`DataConnection.abort`):** kontrol bağlantısı düşünce veri bağlantısının TCP soketi kapatılır. `SSLSocket.close()` yetmiyor: JSSE'de takılı kalan yazmanın bitmesini bekliyor (testte 20 sn'de dönmedi).

Kaynaklar: [Doğrudan paylaşım](https://developer.android.com/training/sharing/direct-share-targets), [Live Updates](https://developer.android.com/develop/ui/views/notifications/live-update), [Notification.ProgressStyle](https://developer.android.com/reference/android/app/Notification.ProgressStyle), [MediaStore.Downloads](https://developer.android.com/reference/android/provider/MediaStore.Downloads)

## 10. Telefonu web kamerası yapma
**Karar: Fenpo'nun kendi hattı Wi‑Fi üzerinden: CameraX `Preview` → `MediaCodec` giriş yüzeyi → H.264/HEVC → TLS. Kamerayı başlatmak için telefonda bir dokunuş gerekiyor. USB için kendi taşımamızı yazmıyoruz; telefon destekliyorsa Android'in yerleşik USB web kamerası modu önerilir.**
- **Uygulamada Camera2 kullanıldı (16 Ekim):** aynı kare hem kodlayıcıya hem kamera ekranındaki önizlemeye gitmeli; CameraX `Preview` kareyi tek yüzeye veriyor, Camera2 bir oturumda iki çıktıyı doğrudan destekliyor. Yakınlaştırma `CONTROL_ZOOM_RATIO`. "Ortala" (yüz algılamayla `SCALER_CROP_REGION`) ve telefonun mikrofonu iyi çalışmadığı için 18 Ekim'de Buğra'nın kararıyla kaldırıldı. Aşağıdaki CameraX notu karar anındaki araştırma.
- CameraX 1.6.2 kararlı (Ağustos 2026). `VideoCapture` dosyaya mux'lanmış çıktı veriyor, `ImageAnalysis` kareyi CPU'ya kopyalıyor; ikisi de akış için yanlış. Doğrusu `Preview` + `SurfaceProvider`'ın `MediaCodec.createInputSurface()` döndürmesi; vizör ve kodlayıcıya aynı kare için `CameraEffect` denenecek.
- Kodlayıcı: `KEY_LOW_LATENCY` sadece çözücü içindir. Kodlayıcıda `KEY_LATENCY`, `KEY_MAX_B_FRAMES=0`, `KEY_PREPEND_HEADER_TO_SYNC_FRAMES`, `KEY_INTRA_REFRESH_PERIOD` (destek varsa), `KEY_REPEAT_PREVIOUS_FRAME_AFTER`; bitrate modu CBR (`isBitrateModeSupported` ile).
- **Kamera FGS:** `camera` türü "kullanımdayken" izni; Android 14+ arka plandan başlatılırsa `SecurityException`. İstisnalar bildirim etkileşimi ve görünür aktivite; CDM yok. Yani PC kamerayı isteyince telefonda "Kamerayı başlat" bildirimi çıkar (tasarımda yazıyor). Başladıktan sonra arka planda sürebiliyor; ekran kapalıyken davranış üreticiye göre değişebilir (A6).
- **Yerleşik USB web kamerası (Android 14 QPR1+):** Üretici açmışsa (Pixel 6+, Galaxy S26) USB tercihlerinden "Web kamerası" seçilir, Windows standart UVC görür. Uygulama bu modu açamaz. Fenpo'nun sanal kamerası devreye girmez; kablolu en düşük gecikme için yönlendirme olarak sunulur.
- **USB taşıma:** `adb forward` geliştirici modu istiyor; AOA Windows'ta WinUSB sürücüsü istiyor (MSIX ile zor); USB tethering her seferinde elle açılıyor ve PC'nin internetini telefona yönlendiriyor. Üçü de ürüne uygun değil. Bu yüzden ana ekrandaki bağlantı çiplerinde Android için USB yok.

Kaynaklar: [CameraX sürümleri](https://developer.android.com/jetpack/androidx/releases/camera), [MediaFormat](https://developer.android.com/reference/android/media/MediaFormat), [EncoderCapabilities](https://developer.android.com/reference/android/media/MediaCodecInfo.EncoderCapabilities), [FGS türleri](https://developer.android.com/develop/background-work/services/fgs/service-types), [Webcam (AOSP)](https://source.android.com/docs/core/camera/webcam), [Pixel web kamerası](https://support.google.com/pixelcamera/answer/14274129), [AOA](https://source.android.com/docs/core/interaction/accessories/aoa), [scrcpy SSS](https://github.com/Genymobile/scrcpy/blob/master/FAQ.md)

## 11. Ekran yansıtma ve PC'den kontrol
**Karar: Mümkün (Aşama 4). MediaProjection → VirtualDisplay → MediaCodec → TLS; kontrol `AccessibilityService.dispatchGesture` ve `performGlobalAction`, metin `getInputMethod().commitText` (API 33). Her oturum telefonda bir onay istiyor, telefon kilitlenince yansıtma duruyor.**
- MediaProjection: her oturumda kullanıcı onayı; API 34+'te onay intent'i veya `MediaProjection` ikinci kez kullanılırsa `SecurityException`. `mediaProjection` FGS türü, onaydan sonra başlatılır. Kullanıcı tek uygulama paylaşımını da seçebilir.
- Android 15: paylaşım sırasında bildirim içeriği, şifre alanları ve OTP gösteren uygulamalar gizlenir. 15 QPR1+: durum çubuğunda büyük çip, **ekran kilitlenince yansıtma durur**. Kilitli telefona PC'den erişim yok. `FLAG_SECURE` pencereler siyah görünür.
- Erişilebilirlik: `isAccessibilityTool=false` (Fenpo bir erişilebilirlik aracı değil). Play için uygulama içinde ayrı ve onay isteyen bir açıklama, Play Console beyanı ve akışı gösteren video gerekiyor; kullanıcının yönettiği uzaktan kontrol açıkça yasak değil, açıkça izinli de değil (TeamViewer ve AnyDesk emsal). Mağaza dışı kurulumda kısıtlanmış ayar adımı (§6).
- Android 16'da `accessibilityDataSensitive` işaretli görünümler araç olmayan servislere kapalı (bankacılık ekranları PC'den kontrol edilemez). Android 17 Gelişmiş Koruma açıkken araç olmayan erişilebilirlik servisleri kapatılıyor (basın, resmi sayfada doğrulanamadı).
- Gecikme: scrcpy 35–70 ms diyor ama `adb shell` ayrıcalığıyla çalışıyor; Fenpo ancak yaklaşabilir.

Kaynaklar: [MediaProjection](https://developer.android.com/media/grow/media-projection), [Android 14](https://developer.android.com/about/versions/14/behavior-changes-14), [Android 15](https://developer.android.com/about/versions/15/behavior-changes-all), [AccessibilityService](https://developer.android.com/reference/android/accessibilityservice/AccessibilityService), [Play: erişilebilirlik API'si](https://support.google.com/googleplay/android-developer/answer/10964491), [Android blog: veri gizliliği](https://developer.android.com/blog/posts/enhancing-android-security-stop-malware-from-snooping-on-your-app-data), [scrcpy](https://github.com/Genymobile/scrcpy)

## 12. En düşük sürüm (minSdk)
**Karar: `minSdk 31` (Android 12), `targetSdk 37`, `compileSdk 37`. İlk karar 33'tü; test telefonu Galaxy S10+ Android 12'de kaldığı ve güncellenmediği için Buğra 31'e indirdi (16 Ekim).**
- Android 12 için ayrı yollar: GATT'ta eski yazma ve bildirim geri çağrıları, CDM'de sonucun pencerenin activity sonucundan okunması (Android 12'de `AssociationInfo` ve ilişki kimliği yok, PC adresle tanınıyor), varlık servisinde adresli geri çağrılar, `POST_NOTIFICATIONS` sadece 13+'ta istenir. Android 12 CDM'i Activity bağlamı istiyor; uygulama bağlamıyla `associate` çöküyor (cihaz testi). Bu telefon Android 13+ yolunu denemiyor; onun için ayrıca bir telefon gerekiyor.
- Güncel sürüm Android 17 (API 37), Pixel'de 16 Haziran 2026'da kararlı. Play, 31 Ağustos 2026'dan beri yeni uygulama ve güncellemelerde targetSdk 36 istiyor.
- Dağılım (kümülatif): Google'ın Android Studio verisi (Aralık 2025) ≥31 %69, ≥33 %58; apilevels.com (Statcounter, Nisan 2026) ≥31 %79, ≥33 %69, ≥34 %55. Fenpo for Android en erken 2027'de yayımlanacağı için ≥33 o zaman %75 civarında olur.
- **33 neden:** CDM'nin kullanışlı yüzeyi (`AssociationInfo`, executor'lı `associate`, `disassociate(int)`, `onDeviceAppeared(AssociationInfo)`) 33'te geliyor; `POST_NOTIFICATIONS` ve uygulama başına dil sistem ayarı 33'te. 31–32 için ikinci bir CDM ve bildirim yolu yazmak gerekirdi. Kısıtlanmış ayarlar zaten 13'ten itibaren var, yani İzinler ekranı tek tip.
- **Alternatif 31 (Android 12):** +%10 erişim; yeni Bluetooth izin modeli ve FGS kuralları 31'de başlıyor. Bedeli: eski CDM varlık API'si (`String` adresli) ve Android 12 için ayrı izin akışı. TLS 1.3 29'dan beri var, yani 29–30 de teknik olarak mümkün ama Bluetooth izinleri konum iznine bağlı; önermiyorum.

Kaynaklar: [Android 17 sürüm notları](https://developer.android.com/about/versions/17/release-notes), [Play target SDK](https://developer.android.com/google/play/requirements/target-sdk), [Android Studio dağılım verisi](https://dl.google.com/android/studio/metadata/distributions.json), [apilevels.com](https://apilevels.com/)

## 13. TLS ve kimlik
**Karar: Telefonun kimliği Android Keystore'da (TEE) üretilen, dışarı çıkarılamayan bir ECDSA P-256 anahtarı ve kendinden imzalı sertifika. TLS 1.3, karşılıklı sertifika sabitleme; BouncyCastle gerekmiyor.**
- `KeyPairGenerator.getInstance("EC", "AndroidKeyStore")`, `KeyGenParameterSpec.Builder(alias, PURPOSE_SIGN)`: `secp256r1`, `setDigests(DIGEST_NONE, DIGEST_SHA256)`, `setCertificateSubject`, `setCertificateSerialNumber`, `setCertificateNotBefore/After` (varsayılanları `CN=fake`, 1970–2048). Keystore sertifikayı kendisi imzalıyor; bunun için kullanıcı doğrulaması ve attestation istenmez.
- **Tuzak:** Conscrypt, çıkarılamayan anahtarla el sıkışmayı `NONEwithECDSA` ile imzalıyor; anahtarda `DIGEST_NONE` yoksa el sıkışma düşer.
- `SSLContext.getInstance("TLSv1.3")`, kendi `X509ExtendedKeyManager`'ımız (Keystore'dan anahtar ve zincir) ve `X509ExtendedTrustManager` (sertifikanın SHA-256'sı QR'daki `fp` ile `MessageDigest.isEqual`). Ağ güvenlik yapılandırması ve CT buna karışmıyor.
- Keystore sertifikasında SAN ve EKU ayarlanamıyor. Windows Schannel istemci sertifikasında bunları isterse sertifika bcpkix (MIT) ile Keystore anahtarı üzerinden yeniden imzalanır; S5 sırasında Windows tarafıyla birlikte denenecek (A3, emülatörde de yapılabilir).
- StrongBox kullanılmaz: yavaş, her cihazda yok, `DIGEST_NONE` desteği belirsiz.
- Keystore anahtarları yedeklenmiyor; kimlik ve eşleşme verisi Auto Backup'tan çıkarılır (`dataExtractionRules`). Telefon değişince yeniden eşleşilir.
- BLE kanalının AES-GCM'i: `javax.crypto` `AES/GCM/NoPadding`, anahtar `PairingResult.ble_channel_key`.

Kaynaklar: [KeyGenParameterSpec](https://raw.githubusercontent.com/aosp-mirror/platform_frameworks_base/main/keystore/java/android/security/keystore/KeyGenParameterSpec.java), [Conscrypt CryptoUpcalls](https://raw.githubusercontent.com/google/conscrypt/master/common/src/main/java/org/conscrypt/CryptoUpcalls.java), [Network security config](https://developer.android.com/privacy-and-security/security-config)

### Eşleşme akışı (Aşama C, uygulandı)
- Protokol `e185f5d` ile uyumlu: BLE mühürlü mesajı `nonce (12) || ciphertext || tag`, en fazla 4096 bayt; `Hello` `os_version` ve `model` taşıyor; `PcStatus` bağlantı durumuna yazılıyor; `PairingRequest.certificate_sha256` ve `PairingResult.ble_service_uuid` artık `reserved`.
- QR kamerayla (CameraX + zxing-cpp) okunur. **Elle kod girişi yok** (Buğra'nın kararı, 16 Ekim): S5'e göre parmak izi taşımayan 6 haneli kod, araya giren saldırgana karşı koruma sağlamıyor. Windows ve iPhone tarafının da aynı kararı alması gerekiyor; DECISIONS.md'ye eklenmeli.
- Telefon QR'daki adresleri sırayla dener; sertifika parmak izi tutmazsa diğer adresleri denemeden durur. `PairingRequest` gönderir, `certificate_sha256` alanını boş bırakır (S5 önerisi 1: PC parmak izini TLS'ten alır). `PairingResult` kabul edilirse aynı bağlantıda `Hello` alışverişi yapılır (S5 önerisi 2) ve yetenekler kesişimle belirlenir.
- PC'nin kimliği, sertifika parmak izi, adresleri ve BLE servis UUID'si DataStore'a; BLE kanal anahtarı Keystore'daki AES-GCM anahtarıyla şifrelenip yazılır.
- Kontrol bağlantısında zarf sınırı PC ile aynı: 1 MB.

### Wi‑Fi kanalı (Aşama C, uygulandı)
- `PcConnection` iki yolu yan yana çalıştırır: BLE (③) ve Wi‑Fi TLS (④). Biri açıkken telefon bağlı sayılır. Her bağlantı `Hello` ile başlar ve ancak PC'nin `Hello`'su gelince "bağlı" sayılır; 15 saniyede gelmezse durum "yanıt yok" olur ve 2 dakika beklenir. Sonra 30 saniyede bir `Ping` atılır; 10 saniyede `Pong` gelmezse hemen ikincisi, o da cevapsız kalırsa yol yeniden kurulur.
- Wi‑Fi yolu Wi‑Fi veya Ethernet ağı varken çalışır (internet şartı yok), soket o ağa bağlanır. Sırayla saklı adresler denenir, hiçbiri cevap vermezse 8 saniye DNS-SD (`_fenpo._tcp`, TXT `id` = PC kimliği). Cevap veren adres listenin başına yazılır. Ulaşılamazsa 5 saniyeden 30 saniyeye kadar artan aralıkla yeniden denenir (BLE 1–60 saniye); ağ değişince ve PC BLE üzerinden `DeviceState.addresses` gönderince hemen. Yeni bir ağ çalışan bağlantıyı bozmaz; ağ kaybolunca ya da PC orada bulunamayınca ötekine geçilir. PC oturumu sürdürebiliyorsa (`CAPABILITY_SESSION_RESUME`) bu iki cümlenin yerini §23’teki “Kopmayan oturum” kararı alır.
- PC `ERROR_CODE_NOT_PAIRED` derse durum "eşleşme yok" olur, ana ekran *Yeniden eşleştir* gösterir, denemeler 15 dakikada bire iner. BLE'de PC bunu söyleyemez (anahtarı yoksa mesajı okuyamaz); telefon, Wi‑Fi "eşleşme yok" derken BLE iki kez sessiz kalırsa aynı sonuca varır. Telefondaki Bluetooth bağı silinirse BLE denemeleri durur ve yeniden eşleştirme istenir.
- **Bu bilgisayarı unut** (Ayarlar): bağlantılar, saklı anahtar ve sayaçlar, CDM ilişkisi ve paylaşım hedefi silinir. PC tarafı ve Android'in Bluetooth eşleşmesi kullanıcıya kalır; pencere ikisini de söyler.
- **PC adı** (`PcName`): QR'daki ad eski Windows sürümlerinde 15 karakterde kesilmiş olabilir. Adlar eşitse ya da kısası en az 15 karakterken biri ötekinin başıysa tutar; i, İ, ı ve I aynı harf sayılır. Bu adla PC bulunamazsa ad olmadan bir kez daha aranır: Android 12'de 15 saniye sonra, 13+'da sistem penceresinin kendi süresi (yaklaşık 20 saniye) dolunca.
- Telefon `CAPABILITY_DEVICE_STATE` sunar ve PC de sunuyorsa `DeviceState`'i (pil, şarj, Rahatsız Etmeyin) `Hello`'dan sonra ve her değişiklikte en iyi yoldan gönderir: Wi‑Fi, yoksa BLE.
- Kalıcı bildirim yolu söyler: "Bağlı, Bluetooth", "Bağlı, Wi‑Fi", "Bağlı, Bluetooth ve Wi‑Fi".

## 14. Kütüphaneler ve sürümler
**Karar: aşağıdaki tablo. Dış bağımlılık sadece özgür lisanslı (F-Droid şartı); Google Play Services, Firebase, ML Kit yok.**

| Konu | Seçim | Neden |
|---|---|---|
| Kotlin | 2.4.21 | Güncel kararlı (8 Ekim 2026) |
| Derleme | AGP 9.4.1, Gradle 9.7.1, JDK 21 (hedef 17) | AGP 9 Kotlin'i kendi içinde getiriyor: `org.jetbrains.kotlin.android` ve kapt yok, KSP var. KGP 2.4.21 Gradle 9.7'ye kadar tam destekli |
| UI | Compose BOM 2026.09.00, Material 3 1.4.0 | Material 3 Expressive (1.5.0) henüz beta; kararlı olunca geçilir |
| Gezinme | Navigation 3 1.2.0 | Kararlı; ekran yığını uygulamanın kendi durumu, Compose ile doğal |
| Eşzamanlılık | kotlinx.coroutines 1.11.0, Flow | Standart |
| DI | Hilt (Dagger 2.60.1, KSP) | En olgun; `@AndroidEntryPoint` servislerde de çalışıyor. Metro hızlı ama her Kotlin sürümünü bekletebilir; Koin'in derleme zamanı denetimi henüz RC |
| Protokol | Square Wire 7.1.0 | Saf JVM, `protoc` ikilisi indirmiyor (F-Droid). `../protocol` klasörünü doğrudan okuyor. `oneof` için `sealed_class` modu: `Envelope.body` üzerinde tam `when` |
| Ayarlar ve eşleşmeler | DataStore 1.2.1 | Küçük veri; Room ancak aktarım geçmişi gerekince |
| Kamera | CameraX 1.6.2 | QR ve web kamerası |
| QR | zxing-cpp Android 3.1.1 | Aktif, ekrandaki QR'da dayanıklı. Yedek: `com.google.zxing:core` 3.5.4 (saf Java). zxing-android-embedded 2021'den beri durgun; ML Kit kapalı kaynak |
| Dil | AppCompat 1.8.0 | `setApplicationLocales` + `autoStoreLocales`; API 33+'te sistemin `LocaleManager`'ı |
| TLS, kripto | Platform (Conscrypt, Keystore, `javax.crypto`) | Ek bağımlılık yok |
| Test | JUnit (saf JVM modüllerde JUnit Platform + `kotlin.test`, Android modüllerinde JUnit 4), kotlinx-coroutines-test, Turbine 1.2.1, Robolectric 4.17, Roborazzi 1.76.0 | Roborazzi, Robolectric niteleyicileriyle (`+night`, `tr`) her ekranı iki tema ve iki dilde fotoğraflar: "tema ve dil her ekranda" kuralının testi |
| Biçim | Spotless 8.10.4 + ktlint 1.8.0 (`ktlint_official`) + compose-rules 0.6.8, Android Lint | detekt 2.0 hâlâ alpha |

Kaynaklar: [Kotlin sürümleri](https://kotlinlang.org/docs/releases.html), [AGP sürüm notları](https://developer.android.com/build/releases/gradle-plugin), [Yerleşik Kotlin'e geçiş](https://developer.android.com/build/migrate-to-built-in-kotlin), [Gradle](https://gradle.org/releases/), [BOM eşlemesi](https://developer.android.com/develop/ui/compose/bom/bom-mapping), [Material 3 sürümleri](https://developer.android.com/jetpack/androidx/releases/compose-material3), [Navigation 3](https://developer.android.com/jetpack/androidx/releases/navigation3), [Wire](https://square.github.io/wire/), [Wire CHANGELOG](https://github.com/square/wire/blob/master/CHANGELOG.md), [Dagger](https://github.com/google/dagger/releases), [Metro uyumluluk](https://zacsweers.github.io/metro/latest/compatibility/), [Koin](https://github.com/InsertKoinIO/koin/releases), [zxing-cpp Android](https://github.com/zxing-cpp/zxing-cpp/tree/master/wrappers/android), [ML Kit barkod](https://developers.google.com/ml-kit/vision/barcode-scanning/android)

## 15. Modül yapısı
**Karar: Now in Android'in sadeleştirilmiş hali, `build-logic` konvansiyon eklentileriyle. Protokol, çerçeveleme ve eşleşme mantığı saf JVM modüllerinde; Android'siz, hızlı test edilir (iOS'taki `FenpoKit` çekirdeğinin karşılığı).**

```
android/
├── settings.gradle.kts, build.gradle.kts, gradle/libs.versions.toml
├── build-logic/convention/     fenpo.android.application, .library, .compose, fenpo.jvm.library, fenpo.hilt
├── app/                        MainActivity (AppCompatActivity), Nav3 NavDisplay, Hilt kökü, manifest, kaynaklar
├── core/
│   ├── protocol/      (JVM)    Wire ile ../protocol'den üretilen tipler, Envelope yardımcıları
│   ├── transport/     (JVM)    [uint32 BE][Envelope] çerçeveleme, oturum ve Hello durum makinesi, BLE parçalama
│   ├── pairing/       (JVM)    fenpo://pair ayrıştırma, eşleşme durum makinesi
│   ├── security/               Keystore kimliği, KeyManager, sabitleyen TrustManager, AES-GCM
│   ├── ble/                    GATT istemcisi, bağ, MTU, yeniden bağlanma
│   ├── connection/             CDM, connectedDevice servisi; BLE + TLS bağlantılarını yönetir; özellikler `PcFeature` ile takılır
│   ├── host/          (JVM)    telefon PC’nin yerine geçince sunucu tarafı: TLS, tek kullanımlık kod, oturum (karar 100)
│   ├── media/                  (Aşama D'de eklendi) H.264 kodlayıcı ve çözücü, ses yakalama ve çalma, telefonun mikrofonu, görüntü bağlantısı
│   ├── data/                   DataStore: ayarlar (tema, dil, özellikler), eşleşmiş PC'ler ve kullanılan PC
│   ├── designsystem/           FenpoTheme, renk rolleri, ortak bileşenler
│   └── testing/                sahteler, test dispatcher'ları, fixture yükleyici
└── feature/
    ├── home/                   ana ekran
    ├── pairing/                QR tarayıcı, elle kod, eşleşme adımları, izinler
    ├── transfers/              aktarımlar, paylaşım hedefleri
    ├── settings/               ayarlar, dil, bildirim gönderen uygulamalar
    ├── camera/                 (Aşama D'de eklendi) kamera ekranı, kamera servisi
    ├── mirror/                 (Aşama D'de eklendi) ekran yansıtma, telefonun sesi, PC'den kontrol (erişilebilirlik servisi)
    ├── remote/                 dokunmatik yüzey, klavye, sunum kumandası, oyun kolu, PC'nin ekranı ve ikinci ekran
    └── notes/                  (Aralık 2026) kendine notlar, metin paylaşımından not
```

- Bağımlılık yönü: `feature → core`, `app → feature + core`. Özellik modülleri birbirine bağlanmaz; Nav3 anahtarları her özelliğin kendi modülünde.
- Sonraki aşamalarda eklenecekler: `feature:camera`, `feature:mirror`, `core:notifications` (bildirim aynalama), `core:messages`. `core:ui` ihtiyaç doğarsa açılır.
- Paket adı `com.fenpo.android` (protokol `com.fenpo.protocol.v1` ile aynı kök). Alan adı çakışırsa DECISIONS #1'deki yedek ad geçerli.

Kaynaklar: [Now in Android](https://github.com/android/nowinandroid)

## 16. Kotlin kod stili ve test
**Karar: Resmi Kotlin kodlama kuralları + Android Kotlin stil rehberi, `ktlint_official` ile zorlanır.**
- Satır sonu LF, girinti 4 boşluk, satır uzunluğu 120. `android/.editorconfig` ktlint ayarlarını taşır (kökteki `.editorconfig`'e dokunmadan; oraya `[*.{kt,kts}]` eklemek istersek önce Buğra'ya sorulur).
- Core modüllerde `explicitApi()`. Public API'lerde İngilizce KDoc. Kod, log ve yorumlar İngilizce.
- Bağımlılıklar constructor injection ile, `private val` olarak alınır (C#'taki "primary constructor + alan" deseninin Kotlin karşılığı):

  ```kotlin
  /**
   * Keeps the Fenpo BLE channel to the paired PC open and reconnects when it drops.
   */
  class BleChannel @Inject constructor(
      private val gattClient: GattClient,
      private val crypto: ChannelCrypto,
      @IoDispatcher private val dispatcher: CoroutineDispatcher,
  ) {
      /**
       * Connects to the PC and suspends until the channel is ready.
       */
      suspend fun connect(address: String) { ... }
  }
  ```

- Asenkron iş `suspend` fonksiyon ve `Flow`; `GlobalScope` yok, kapsamlar sahibine bağlı (servis, ViewModel). Bloklayan G/Ç `Dispatchers.IO`'da, dispatcher enjekte edilir.
- UI durumu ViewModel'de `StateFlow`, ekranda `collectAsStateWithLifecycle`. Composable'lar durumsuz, durum ve olaylar parametreyle.
- Metin sadece `strings.xml`'de (`values` English, `values-tr` Türkçe, ikisi birlikte güncellenir; `values-de`, `-es`, `-fr`, `-it`, `-pt-rBR`, `-ru` sonra çevrilir, eksik kalanı lint söyler); renk sadece `MaterialTheme.colorScheme` ve Fenpo'nun genişletilmiş rolleri. Kodda sabit metin ve renk yok; Android Lint `HardcodedText` hata seviyesinde.
- Protokol ve ayrıştırıcı kodunda Java'nın `toLowerCase()`/`toUpperCase()`'i yok (Türkçe "I" sorunu); Kotlin'in `lowercase()`'i yerel ayardan bağımsız.
- Testler: saf JVM modüllerde birim testleri; Android modüllerinde Robolectric; her ekran için Roborazzi görüntüsü (açık, koyu × Türkçe, English). Ayrıştırıcı fixture'ları `src/test/resources/fixtures/`.

Kaynaklar: [Kotlin coding conventions](https://kotlinlang.org/docs/coding-conventions.html), [Android Kotlin style guide](https://developer.android.com/kotlin/style-guide), [ktlint](https://pinterest.github.io/ktlint/), [compose-rules](https://mrmans0n.github.io/compose-rules/)

## 17. Tema ve dil
**Karar: Görünüm (Sistem, Açık, Koyu) DataStore'da; Dil (Sistem dili, Türkçe, English; 30 Aralık 2026'dan beri Deutsch, Español, Français, Italiano, Português (Brasil), Русский da) AppCompat'ın uygulama dili API'siyle, yeniden başlatmasız. Dinamik renk (duvar kâğıdı) kapalı.**
- Renk şemaları `design/android/android.html`'deki "Renk rolleri" tablosundan; `lightColorScheme`/`darkColorScheme` + başarı (Yaprak) için genişletilmiş renk. Sistem çubukları `enableEdgeToEdge`.
- Tema: `theme_mode` DataStore'da, ilk kare doğru temayla çizilsin diye açılış ekranı değer gelene kadar tutulur. Seçim Compose'da uygulanır (`FenpoTheme(darkTheme = …)`), sistem çubuklarının simge rengi `enableEdgeToEdge` ile aynı değerden gelir. `AppCompatDelegate.setDefaultNightMode` kullanılmıyor: her değişiklikte aktiviteyi yeniden oluşturuyor, Compose ise anında geçiyor.
- Dil: `androidResources { generateLocaleConfig = true }`, `res/resources.properties` içinde `unqualifiedResLocale=en-US`; `AppLocalesMetadataHolderService` + `autoStoreLocales=true`. API 33+'te seçim sistemin Ayarlar > Uygulamalar > Fenpo > Dil ayarıyla aynı yerde; paylaşım hedefleri, kutucuklar ve bildirimler de aynı dili kullanır. iOS'taki gibi sistem ayarına yönlendirmek yerine uygulama içinde seçim, çünkü Android bunu tutarlı biçimde destekliyor.

Kaynaklar: [Uygulama başına dil](https://developer.android.com/guide/topics/resources/app-languages)

## 18. CI
**Karar: `.github/workflows/android.yml`, `ubuntu-latest`, sadece `android/**` ve `protocol/**` değişince.**
- `actions/checkout@v7`, `actions/setup-java@v6` (Temurin 21), `gradle/actions/setup-gradle@v6` ve `cache-provider: basic` (varsayılan önbellek bileşeni kapalı kaynak).
- `./gradlew spotlessCheck lintDebug test verifyRoborazziDebug assembleDebug` (AGP 9 Android birim testlerini sadece debug için oluşturuyor). Ekran görüntüleri `src/test/screenshots/` altında repoda; Windows'ta kaydedilenlerin Linux runner'da %0,5 eşik içinde kaldığı ilk CI koşusunda görülecek.
- Yerel derleme: [android/README.md](../android/README.md).
- Sürüm imzalı APK'yı etiketle GitHub Releases'a koyan ikinci iş Aşama B'den sonra; imza anahtarı repo sırrında.

Kaynaklar: [setup-gradle](https://github.com/gradle/actions/blob/main/docs/setup-gradle.md), [setup-java](https://github.com/actions/setup-java/releases), [checkout](https://github.com/actions/checkout/releases)

## 19. Dağıtım
**Karar: Sıra: (1) GitHub Releases'ta kendi anahtarımızla imzalı, tekrarlanabilir APK, (2) IzzyOnDroid, (3) F-Droid ana depo (geliştirici imzalı tekrarlanabilir derleme), (4) Google Play en son, SMS ve erişilebilirlik beyanlarıyla.**
- **Geliştirici doğrulaması:** 30 Eylül 2026'dan beri Brezilya, Endonezya, Singapur ve Tayland'da katılımcı mağazalardan kurulumda zorunlu; 2027'de sertifikalı cihazlarda her kurulum için global olacak, Türkiye ilk dalgada yok. Paket adı şimdiden Android Developer Console'a kaydedilmeli: tam hesap (kimlik + 25 $) veya 20 cihaza kadar ücretsiz "limited distribution". Açık kaynak kayıt rehberi F-Droid'in yeniden imzaladığı APK parmak izini eklemeye izin veriyor. 2027 sonrası kayıtsız APK sadece "advanced flow" (24 saat bekleme) veya `adb` ile kurulabilir. Milvasoft hesabıyla kayıt önerilir.
- **F-Droid:** Play Services, Firebase, ML Kit yasak; araç zinciri tamamen özgür. Wire seçimi `protoc` ikilisi sorununu baştan kaldırıyor. Foojay toolchain otomatik indirmesi kullanılmaz. Tekrarlanabilir derlemede F-Droid kaynaktan derler, eşleşirse bizim imzalı APK'mızı yayınlar; böylece GitHub, IzzyOnDroid ve F-Droid aynı imzayı taşır ve kullanıcı kaynak değiştirse de güncelleme alır. Sunucusuz uygulamaya NonFreeNet anti-özelliği uygulanmaz.
- **IzzyOnDroid:** GitHub sürümlerindeki APK'yı alıyor, FOSS şartı, VirusTotal ve imza tutarlılığı denetimi. Codeberg'de issue ile başvurulur.
- **Play:** Kişisel hesapta 12 test kullanıcısı × 14 gün kapalı test şartı; targetSdk 36+ (1 Kasım 2026 uzatması). Riskler: SMS/Call Log beyanı (§7), erişilebilirlik beyanı ve videosu (§11), FGS türü beyanı. Play sürümü ayrı bir `play` flavor'ı; beyan onaylanmayan özellik o flavor'da kapalı.

Kaynaklar: [Geliştirici doğrulaması](https://developer.android.com/developer-verification), [SSS](https://developer.android.com/developer-verification/guides/faq), [Açık kaynak kaydı](https://developer.android.com/developer-verification/guides/open-source-app-registration), [Play test şartı](https://support.google.com/googleplay/android-developer/answer/14151465), [F-Droid Inclusion Policy](https://f-droid.org/docs/Inclusion_Policy/), [Anti-Features](https://f-droid.org/docs/Anti-Features/), [Reproducible Builds](https://f-droid.org/docs/Reproducible_Builds/), [IzzyOnDroid](https://apt.izzysoft.de/fdroid/index/info)

## 20. Protokol ve Windows tarafına etkisi
Her protokol değişikliği ayrı bir `protocol: ...` commit'i olur ve Buğra'ya sorulur. Durum (16 Ekim):

| Konu | Gereken | Ne zaman |
|---|---|---|
| Medya kontrolü | **Önerildi:** `media.proto`, `faf81f1`. Android'de AMS yok. Şu an çalan ve medya komutları için bir `Capability` ve Envelope aralığı yok; `CAPABILITY_NOTIFICATION_MIRROR` bunu kapsamıyor | Aşama D, ayrı yetenek önerilecek |
| Bildirim aynalama | 90–96: bildirim, kaldırma, anlık görüntü sonu, kapat, eylem ve yazılı yanıt, uygulama simgesi | **Yapıldı:** `aedd2c0`, `bfd7921` (§22), `main`'e onayla |
| Mesajlar | 100–109: sadece MAP'i olmayan telefonlar için (§5) | Aşama D, MAP sonucuna göre |
| `Hello` | İşletim sistemi sürümü ve model adı (DECISIONS #30, S5 commit'i); Android'de "Android 17, Pixel 9" | **Yapıldı:** `e185f5d` |
| Hassas pano | `ClipboardItem`'da "hassas" işareti (şifre yöneticisinden kopyalanan) | **Önerildi:** `faf81f1` (§22) |
| Yakınlık | Telefonun ölçtüğü RSSI (`DeviceState` içinde veya ayrı mesaj, §4) | **Önerildi:** `DeviceState.ble_rssi_dbm`, `faf81f1` |
| Kamera isteği | PC kamerayı isteyince telefon "dokunuş bekleniyor" durumunu bildirebilmeli (§10) | Aşama 4 |

Windows tarafı için notlar:
- **Uyandırma:** Android'de Fenpo'yu PC yaklaşınca CDM uyandırıyor; bunun için PC, Fenpo çalıştığı sürece Fenpo servis UUID'siyle reklam yapmalı (S4'ün Windows tarafı).
- **Yakınlık kilidi:** DECISIONS #29 iPhone'un reklam RSSI'sine dayanıyor. Android telefon kendiliğinden reklam yapmıyor; öneri RSSI'yi telefonun ölçüp göndermesi (§4).
- **Arayüz metinleri:** `design/desktop/desktop.html` iPhone'a göre yazılmış ("iPhone'um", "WhatsApp gibi uygulamalarda yanıt yazılamıyor"). Android eşleşince bildirimlerde yanıt kutusu her uygulamada olabilir, "telefonda aç" düğmesi olmaz (§6), mesajlar ekranında RCS notu gerekir (§7).

## 21. Cihazda doğrulanacaklar
Gerçek telefon (DECISIONS #27) ve Windows'ta Fenpo BLE çevre birimi (S4'ün Windows tarafı) gerekiyor. Aşama C'den önce, iPhone'daki spike'ların karşılığı olarak küçük denemeler.

| # | Deneme | Neyi cevaplıyor | Olmazsa |
|---|---|---|---|
| A1 | CDM ilişkisi + varlık olayları, Windows `GattServiceProvider` reklamıyla | PC yaklaşınca Fenpo uyanıyor mu, Windows'un reklam adresi dönüyor mu, bağdan sonra çözülüyor mu | Servis UUID filtreli `PendingIntent` taraması |
| A2 | BLE bağlantısı, bağ, MTU, `tx` bildirimleri; bir gün boyu bağlı kalma (Pixel ve Samsung) | Gerçek kullanımda kopma ve yeniden bağlanma, OEM öldürmesi | Kurulumda üreticiye göre pil adımı |
| A3 | Keystore anahtarlı karşılıklı TLS 1.3 ↔ Windows `SslStream` | Schannel, Keystore'un ürettiği sertifikayı kabul ediyor mu | bcpkix ile yeniden imzalanan sertifika |
| A4 | Windows'taki MAP, PBAP ve HFP kodu test telefonuyla | Klasik Bluetooth kodu Android'de yeniden kullanılabiliyor mu | SMS Fenpo kanalından (`CAPABILITY_MESSAGES`) |
| A5 | Profilsiz CDM ilişkisiyle OTP içeren bildirim | Fenpo OTP sansüründen muaf mı | PC'de "içerik gizlendi" metni |
| A6 | Kamera FGS'si ekran kapalıyken | Web kamerası telefon kilitlenince sürüyor mu | "Ekranı karart" modu ekran açık kalarak |

A3 emülatörde de yapılabilir; diğerleri gerçek Bluetooth istiyor.

### Açık: bağlantının ayakta kalması ve onarım (Aralık 2026)

Kod yazıldı, birim testleri var; aşağıdakilerin hiçbiri cihazda denenmedi.

| # | Deneme | Beklenen |
|---|---|---|
| B1 | Telefonu yeniden başlat, kilidini aç, Fenpo'yu açma. Android 12, 14, 15, 16; bir de Xiaomi | Bildirim kendiliğinden gelir, bağlanır; log'da reddedilen başlatma yok |
| B2 | Uygulama sürecini öldür (`adb shell am kill`, Xiaomi'de son uygulamalardan silmek), sonra Fenpo'yu aç | Başka bir işlem olmadan bağlanır, çökme yok |
| B3 | PC masadayken 8 saat log: "PC disappeared" geliyor mu | Gelse de Wi‑Fi bağlantısı kopmaz |
| B4 | Bluetooth adımını iptal et, eşleştirme ekranından çık | Wi‑Fi ile bağlı kalır |
| B5 | "Yakındaki cihazlar" iznini kapat, Fenpo'yu aç, kapat, izni geri ver. Android 12 ve 17 | Açıkken Wi‑Fi (17'de belki değil), ana ekranda nedeni; izin gelince servis başlar; çökme yok |
| B6 | Servis çalışırken aynı PC ile ve başka bir PC ile yeniden eşleş | Yeni anahtar hemen kullanılır; aynı PC’nin eski ilişkisi silinir, öbür PC’ninki durur |
| B7 | PC'de telefonun eşleşmesini kaldır | Telefon iki yolda da "bağlı" demez, *Yeniden eşleştir* gösterir |
| B8 | Android'in Bluetooth ayarlarında PC'yi unut | BLE denemeleri durur, onarım gösterilir, Wi‑Fi sürer. Android dönen adresle `ACTION_BOND_STATE_CHANGED` gönderiyor mu |
| B9 | *Bu bilgisayarı unut*, sonra yeniden eşleş | Bildirim ve CDM ilişkisi gider; yeniden eşleşme çalışır |
| B10 | Adı 15 karakterden uzun bir PC; sonra adı değiştirilmiş bir PC. Android 12 ve 13+ | İlk aramada bulunur; ikincisinde ikinci pencere açılır. Android 12 ikinci `associate` çağrısını kabul ediyor mu, 13+ süre dolunca 2 sonucunu veriyor mu |
| B11 | Telefonun Wi‑Fi'sini 10 saniye kapat; Bluetooth'u kapat aç; ikinci bir ağ (Ethernet) tak | Yollar saniyeler içinde döner; ikinci ağ çalışan bağlantıyı kesmez |
| B12 | Ekran 1 saat kapalı, sonra PC'den çaldır. Pixel ya da Samsung ve Xiaomi | Telefon çalar |
| B13 | PC'yi 20 dakika kapat, sonra aç | Bildirim "PC bekleniyor" olur; PC açılınca varlık olayıyla ya da en geç 15 dakikada bağlanır |

### Açık: Aralık 2026 özellikleri

Kod, birim testleri ve ekran görüntüleri var; hiçbiri cihazda denenmedi. Windows karşılığı gerekenler PC'nin yeni sürümünü de ister.

| # | Deneme | Beklenen |
|---|---|---|
| C1 | Eşleştirme: PC'de *Eşleştir*'e basmadan bekle; reddet; başka kod okut; internetsiz Wi‑Fi'de eşleş | Her durumda doğru açıklama ve düğme; internetsiz ağda da eşleşir |
| C2 | Xiaomi, Huawei, Oppo ve benzerinde otomatik başlatma satırı | Üreticinin ekranı açılır; başka telefonda satır yok |
| C3 | 1 GB dosyada Wi‑Fi'yi yarıda kes ve aç; iki yönde. Bir de Fenpo'yu öldürerek, bir de PC'yi gönderim sırasında uyutarak | Kaldığı yerden sürer, dosya aynı; PC uyuyunca birkaç saniyede "bekliyor" yazar |
| C4 | PC'den albüm, tür ve ad süzgeci | Liste telefondakiyle aynı |
| C5 | Fotoğraf yedekleme: aç, fotoğraf ve video çek, telefonu yeniden başlat, Wi‑Fi'siz çek, sonra bağlan. Kısmi fotoğraf izniyle de | Yalnızca yeniler, birer kez, Wi‑Fi'de |
| C6 | PC komutu, onay isteyen komut | Çalışır, sonucu görünür |
| C7 | Uyuyan PC'yi uyandır (kablolu ve Wi‑Fi adaptör) | PC uyanır, bağlanır |
| C8 | PC yokken panoyu gönder, 5 dakika içinde ve sonra bağlan | İlkinde gider, ikincisinde gitmez |
| C9 | Widget: üç boy, iki tema, Fenpo kapalıyken her düğme. Pixel, Samsung ve Xiaomi | Düğmeler Fenpo'yu açmadan çalışır; ad ve durum doğru kalır |
| C10 | "Dosya gönder" ve "PC bağlantısı" kutucukları, kilit ekranında da | Dosya seçici açılır; bağlantı kesilir ve geri gelir |
| C11 | Bağlantıyı kes, telefonu yeniden başlat, PC'ye yaklaş | "Şimdi bağlan"a kadar bağlanmaz |
| C12 | Sessiz saatler ve gizli metin; ayarı PC'de bildirim dururken değiştir | Sessizde PC'de açılmaz; metin PC'de de gizlenir |
| C13 | PC'den yanıt yazarken telefonda bildirimi kapat | Yanıt telefonda bildirim olur, kopyalanır |
| C14 | Bağlantı uyarısı 5 dakika, ekran kapalı; bir de telefon uzun süre masada dururken (Doze) | Bir kez gelir, PC dönünce gider. Doze'da birkaç dakika geç kalabilir |
| C15 | Havada fare: yön, hız, el titremesi; dikey ve yatay tutuş | İmleç telefonun döndüğü yöne gider. Hız ve eşik tahmindir (`AirMouse`) |
| C16 | Fare ekranındaki mikrofon, Türkçe | Telefonun konuşma ekranı açılır, metin PC'ye yazılır |
| C17 | "Fotoğraflar PC'de"yi bağlıyken kapat ve aç | Bağlantı bir an yenilenir, PC değişikliği görür |
| C18 | Sorun raporunu paylaş | İçinde ad, adres ya da metin yok |
| C19 | 1.0.4'ün üstüne güncelle | Ana ekranda yenilikler kartı bir kez çıkar |
| C20 | Yedekleme: PC'nin yedek sürücüsünü çıkar ya da diskini doldur, 5 fotoğraf çek, sonra düzelt | Ayar ekranı kaydedilemediğini yazar; düzelince beşi de gider |
| C21 | Yedekleme: aynı anda çok fotoğraf ekle (başka uygulamadan toplu içe aktarma) | Hepsi gider, hiçbiri atlanmaz |
| C22 | PC yokken resim kopyala, Bluetooth Wi‑Fi'den önce bağlansın | Resim Wi‑Fi açılınca gider |
| C23 | Widget'tan "Dosya gönder": dosyayı seç, beklerken telefonu döndür ya da temayı değiştir | Dosya bir kez gider, ekranda görünmez pencere kalmaz |
| C24 | Aktarım sürerken bağlantıyı kes; bir de PC'yi kaldır; bir de PC uzaktayken iptal et | PC iptali görür, aktarım kendiliğinden yeniden başlamaz |
| C25 | PC'de bir numarayı ara: adla, adsız, `*100#`, telefon kilitliyken | Tek bildirim çıkar, dokununca çevirici numarayla açılır, kendiliğinden aramaz |
| C26 | Kamera ışığı: PC'den ve telefondan aç, öne çevir, durdur, telefonu dik ve yatay tut. PC'den 1,7 yakınlaştırma | Işık iki tarafta aynı görünür; önde ve durunca söner. Dik tutunca geniş açının ışığı yoksa düğme kaybolur |
| C27 | Resimli bildirim: WhatsApp ya da Telegram'da resim, ekran görüntüsü bildirimi; Wi‑Fi'de ve yalnız Bluetooth'ta | Wi‑Fi'de resim PC'de görünür, Bluetooth'ta bildirim resimsiz gelir |
| C28 | Ayarlar › PC'de görünen klasörler: Belgeler, DCIM, hafıza kartı ve bir bulut klasörü ekle; depolamanın kökünü ve İndirilenler'i seçmeyi dene; telefonu yeniden başlat | Seçilenler PC'de açılır ve yeniden başlatınca kalır; Android kökü ve İndirilenler'i seçtirmez |
| C29 | "PC değişiklik yapabilsin" açıkken PC'den aynı adlı dosya ekle, eklerken Wi‑Fi'yi kes ve geri aç; bir de telefonda iptal et | Eski dosya durur, yenisi numara alır; kaldığı yerden sürer; iptalde yarım dosya kalmaz |
| C30 | Kartı çıkar, sonra Android ayarlarından Fenpo'nun klasör erişimini kaldır | Ayar ekranı "Klasör bulunamıyor" der, PC'de klasör görünmez, uygulama çökmez |
| C31 | PC'ye dosya gönderirken Wi‑Fi'yi kes, telefonda iptal et, bağlan | PC'deki satır bağlanınca "İptal edildi" olur |
| C32 | PC'den **Fotoğraf çek**: Fenpo önde, arkada, telefon kilitliyken; bildirim izni kapalıyken; kamera izni hiç verilmemişken | Öndeyken kamera hemen açılır, diğerlerinde bildirimle; fotoğraf PC'ye doğru yönde gelir; izin yoksa PC "gelmedi" der |
| C33 | PC'den **Belge tara**: koyu masada beyaz kâğıt, açık masada kâğıt, gölgeli kâğıt; köşe sürükle, sayfa ekle, tekrar çek | Koyu masada köşeler kendiliğinden doğru bulunur; PDF düz ve beyaz çıkar, renkli yerler renkli kalır |
| C34 | Geliştirici seçeneklerinde "Etkinlikleri saklama" açıkken C32 ve C33; kamera açıkken telefonu çevir | Çekilen kaybolmaz, kamera ikinci kez açılmaz |
| C35 | Kamera açıkken PC'den vazgeç; PC'den ikinci bir istek yap; Wi‑Fi kapalıyken gönder ve 1 dakika içinde aç | Ekran kapanır ve söylenir; yalnız yeni istek geçerlidir; Wi‑Fi gelince dosya gider |
| C36 | Üç sayfa çekince ana ekrana dön, Son uygulamalar'dan geri gel; bildirimi yana kaydır; bildirim kanalını kapatıp PC'den iste | Sayfalar durur; kaydırınca PC'de istek biter; kanal kapalıyken PC "gelmedi" der |
| C37 | Kamera açıkken ana ekrana dön, PC'den vazgeç ve yeniden iste, yeni bildirime dokun | İlk kamera kapanır, yeni istek kendi kamerasıyla açılır |
| C38 | Kamera izni sorulurken telefonu çevir | İzin bir kez sorulur, istek düşmez |
| C39 | Ayarlar › Ana ekran'da kartların ve kısayolların sırasını değiştir, birkaçını gizle, uygulamayı kapatıp aç | Ana ekran seçtiğin gibi görünür ve öyle kalır; gizlenen kısayolun özelliği (paylaş menüsü, hızlı ayarlar) çalışır |
| C40 | TalkBack açıkken aynı ekranda bir satırı aşağı taşı ve gizle; yazı boyutunu en büyük yap | Düğmeler satırın adını söyler; satırlar üst üste binmez |
| C41 | Sekmeler arasında hızla geç, bir ekrana girip geri dön (düğmeyle ve kenardan kaydırarak); sonra Erişilebilirlik’ten animasyonları kaldırıp yinele | Kartlar sırayla gelir, hiçbiri görünmez kalmaz; geri dönünce yeniden oynamaz; animasyonlar kapalıyken her şey hemen yerindedir |
| C42 | Her sekmede en alta kaydır; hareketle ve üç düğmeyle gezinmede, yazı en büyükken | Son satır yüzen çubuğun üstünde kalır, çubuğun yazıları taşmaz |
| C43 | Ana ekran düzeninde bir satırı taşı; dosya gönderirken Aktarımlar’a bak; PC’nin bağlantısını kesip geri getir | Satır yeni yerine kayar, çubuk akarak dolar, kart yumuşakça büyüyüp küçülür |
| C44 | Telefon ve PC’de Tailscale (sonra WireGuard) açıkken evde bir kez bağlan; Wi‑Fi’yi kapat, mobil veride bekle | Kart “VPN” der, bildirimler ve dosya gider, fotoğraf yedekleme “Wi‑Fi bekleniyor” der |
| C45 | VPN’den bağlıyken evin Wi‑Fi’sine gir; sonra PC’nin olmadığı bir Wi‑Fi’ye gir | Evde bir iki dakika içinde Wi‑Fi’ye geçer; öteki Wi‑Fi’de VPN bağlantısı kopmaz |
| C46 | Yalnız internet VPN’i (tam yönlendirme) açıkken evde ve dışarıda dene | Evde Wi‑Fi’den bağlanır; dışarıda boşuna denemez, kart bağlı değil der |
| C47 | Wi‑Fi kapalı, telefon PC’ye USB kablosuyla bağlı: USB ile internet paylaşımını aç (Samsung ve Pixel) | 15 saniye içinde bağlanır, kart “USB” der; dosya gidip gelir |
| C48 | PC telefonun hotspot’una bağlıyken aynısı | Kart “Hotspot” der |
| C49 | PC sekmesinden PC’nin sesini aç; ekranı kapat, 10 dakika müzik dinle; video ile dudak uyumuna bak | Ses kesilmez, gecikme rahatsız etmez, PC hoparlörü (ayarlıysa) susar ve bitince geri gelir |
| C50 | Ses çalarken telefonu ara; kulaklığı çıkar; Wi‑Fi’yi kapat; bildirimi kilit ekranından durdur | Her birinde durur, kendiliğinden yeniden başlamaz |
| C51 | Fenpo kapalıyken (yalnız servis çalışırken) sesi PC’den başlat, Android 14, 15 ve sonrası | Ya hemen çalar ya da “duymak için dokun” bildirimi gelir |
| C52 | PC’den telefonun sesini iste, izin ver, telefonda video oynat; sonra kilitle | Ses PC’den gelir; telefon kilitlenince (Android 15 QPR1+) biter ve PC bunu söyler |
| C53 | Aynı isteği reddet; mikrofon izni kapalıyken dene; ekran paylaşımı açıkken dene | PC hemen “durdu” ya da “olmadı” der, takılı kalmaz |
| C54 | PC’nin ekranını telefonda aç; dokun, basılı tut, sürükle, iki parmakla kaydır ve büyüt | Görüntü 2 sn içinde gelir, tıklama parmağın altına düşer, çift dokunma çift tıklar |
| C55 | PC’nin ekranı açıkken ekran seç, klavyeden yaz, telefonu ters yana çevir, uygulamadan çık ve dön | Seçilen ekran gelir, yazı PC’ye gider, çıkınca PC göstermeyi bırakır, dönünce yeniden gelir |
| C56 | PC kilitliyken ve Windows’ta izin kapalıyken PC’nin ekranını aç | Nedeni ve ne yapılacağı yazar, “Yeniden dene” çalışır |
| C57 | Erişilebilirlik’te Fenpo’yu aç; PC’de telefonu ekranın yanına sürükle, fareyi o kenardan telefona geçir, telefonda tıkla, basılı tut, sürükle, tekerleği çevir, sonra aynı kenardan geri çık | İmleç telefonda görünür ve takılmadan gezer; her hareket yerine düşer; geri çıkınca fare PC’de aynı yükseklikte sürer |
| C58 | İmleç telefondayken PC klavyesiyle bir mesaja, tarayıcıya ve parola alanına yaz; ok, silme, Ctrl+A/C/X/V ve Enter’ı dene (Android 12 ve 13+) | Yazı imlecin yerine girer, tuşlar çalışır; Android 12’de parola alanına yazmaz |
| C59 | İmleç telefondayken bir dakika bekle; ekranı kilitle; Wi-Fi’yi kapat; hizmeti kapat | Her birinde imleç kaybolur ve fare PC’ye döner |
| C60 | Telefonda not yaz, değiştir, sil ve geri al; PC’de de aynısını yap; bir cihaz bağlı değilken ikisinde de aynı notu değiştir, sonra bağla | Her değişiklik ötekinde birkaç saniyede görünür; bağlanınca iki listede de son değişiklik kalır |
| C61 | Tarayıcıdan bir yazı seç, Paylaş > “Not olarak sakla” | Metin önce gösterilir, Kaydet deyince listeye ve PC’ye gelir |
| C62 | Büyük bir dosyayı iki yönde de gönder; telefondan duraklat, PC’den sürdür, sonra tersini yap; duraklatılmışken Wi-Fi’yi kapat, 15 dakika sonra aç | İki cihazda da “Duraklatıldı” yazar; sürdürünce kaldığı yerden gider, dosya sağlam biter |
| C63 | Ayarlar > PC’den parlaklık ve ses: iki izni de ver; PC’den parlaklığı, zil ve alarm sesini, zil modunu değiştir; sonra telefondan değiştir | İki yönde de bir saniye içinde aynı olur; parlaklık çubuğu iki cihazda aynı yerdedir. Sessiz, bazı telefonlarda Rahatsız Etmeyin’i de açar |
| C64 | İki izni geri al, PC’den parlaklığı ve sessizi dene | Telefonda bir şey değişmez, PC izin gerektiğini söyler; sesler çalışır |
| C65 | PC sekmesini aç, sona in; PC’de Görev Yöneticisi ile karşılaştır; sonra başka sekmeye geç | Sayılar yakındır ve 2 saniyede bir yenilenir; sekmeden çıkınca PC ölçmeyi bırakır |
| C66 | PC’de komutlara simge ve renk ver, sırasını değiştir; telefonda PC > Komutlar | Pano aynı sıra, simge ve renkte; “önce sor” işaretli komut dokununca sorar |
| C67 | Eşleşmiş bir telefonda Fenpo’yu bu sürüme güncelle, aç | PC yeniden eşleştirme istemeden iki yoldan da bağlanır; fotoğraf yedekleme olduğu gibi sürer, ekranlar aynıdır |
| C68 | Ana ekrandaki artıdan ikinci PC’yi eşleştir; adın yanındaki menüden ve Ayarlar > Bilgisayarlar’dan iki PC arasında gidip gel, bir kez de Wi‑Fi kapalıyken | Birkaç saniyede seçilen PC’ye bağlanır, öbürü telefonun gittiğini görür, kod yeniden sorulmaz; kutucuk, widget ve paylaş menüsü seçilen PC’ye gider |
| C69 | Büyük bir dosya giderken, PC’nin sesi çalarken, web kamerası ve ekran yansıtma açıkken (ayrı ayrı) öbür PC’ye geç | Aktarımda önce sorar; hepsi biter, yeni PC’de hiçbiri kendiliğinden başlamaz ve ona bir şey gitmez |
| C70 | Fotoğraf yedeklemeyi A için aç, B’ye geç, fotoğraf çek, A’ya dön | B’de anahtar kapalıdır ve fotoğraf B’ye gitmez; A’ya dönünce A’ya gider |
| C71 | İki PC varken kullanılanı unut, yeniden ekle, sonra kullanılmayanı unut (Android 12 ve 13+) | İlkinde öbür PC ile sürer; ikincisinde bağlantı kesilmez. Kalan PC’nin Android’deki ilişkisi durur, uzaklaşıp gelince yine bağlanır |
| C72 | Dosya seçicide A’nın bir belgesini açık tut, B’ye geç, belgeyi kaydet | Belge B’ye gitmez; seçici B’nin klasörlerini gösterir |
| C73 | PC’de bir klasörü telefonun bir klasörüyle eşitle; dosyayı iki tarafta sırayla değiştir (dahili depo ve SD kart) | Yeni dosya aynı adla gelir, “.fenpo-old” dosyası kalmaz |
| C74 | PC sekmesinden Oyun kolu’nu aç; oyunda iki çubuk, tetik ve düğmelere aynı anda bas (en az beş parmak) | Hepsi aynı anda çalışır, parmak kalkınca hiçbir düğme basılı kalmaz |
| C75 | Oyun kolu, kamera deliği olan küçük telefonda ve tablette; hareketle gezinme açık | Düğmeler deliğin altında kalmaz, başparmakla hepsine yetişilir; kenardan basınca oyundan çıkmaz |
| C76 | Çubuğa kısa dokunup hemen yeniden bas; L3 ve R3’e bas | İkisi de çubuğa basmak sayılır |
| C77 | Oyun titreşim göndersin; titreşimi PC durdurmadan bağlantıyı kes | Telefon oyunla titrer, bağlantı gidince en geç iki saniyede durur |
| C78 | Oyun kolu açıkken Wi‑Fi’yi kapatıp aç; PC’den kapat; başka uygulamaya geçip dön | Koptuğunu söyler ve kendiliğinden yeniden açılır; PC kapatınca “yeniden aç” ister; çıkınca PC’de basılı tuş kalmaz |
| C79 | Telefona Bluetooth’lu ve USB’li bir oyun kolu bağla, sonra çıkar | Onun düğmeleri PC’ye gider, ekrandakiler soluklaşır; çıkarınca geri gelir. B düğmesi sayfayı kapatmaz |
| C80 | PC’de sanal kol yokken aç | “Klavye ve fare tuşları” yazar ve kısa açıklama çıkar; “Tamam” deyince gider |
| C81 | Telefonun mikrofonunu PC sekmesinden aç, izin ver, konuş; sonra ekranı kapat ve on dakika bekle | PC’deki uygulama duyar, ses ekran kapalıyken de kesilmez; seviye çizgisi sesle oynar |
| C82 | Fenpo arkadayken PC’den başlat: bildirime dokun, kaydırıp at, hiç dokunma; bildirimler kapalıyken dene | Dokununca başlar; atınca ve bir dakika sonra PC “durdu” der; bildirim kapalıysa “olmadı” der |
| C83 | Mikrofon iznini iki kez reddet, sonra yeniden dokun | Satır izin gerektiğini söyler, Android’in uygulama ayarı açılır |
| C84 | Mikrofon açıkken telefonla ve WhatsApp’tan arama al, görüş, kapat | Görüşme boyunca PC sessizlik alır, bitince mikrofon sürer; arama bozulmaz |
| C85 | Bildirimden ve kilit ekranından sesi kapat, aç, durdur; PC’yi kapat | Hepsi hemen etki eder; PC gidince mikrofon ve Android’in yeşil noktası kapanır |
| C86 | “Ham ses”i aç, müzik çal; PC’nin sesi telefonda çalarken mikrofonu kullan | Müzik boğulmaz; normal kipte PC’nin sesi geri dönmez |
| C87 | İkinci ekranı aç, bir pencereyi oraya taşı; telefonu dik ve yan tut | Görüntü çubuksuz bütün ekranı doldurur; çevirince yarım saniyede yeni biçimi alır |
| C88 | İkinci ekrandan “PC’nin ekranı”na geç, geri dön, sayfadan çık | Çıkınca Windows’taki ek ekran kaybolur, pencereler geri gelir |
| C89 | PC’de ekran sürücüsü yokken ve ekran açıkken sürücü kaldırılınca | Seçenek görünmez; açılamazsa bunu söyler ve PC’nin kendi ekranını önerir |
| C90 | PC’de telefonun doluluğuna bak, Ayarlar › Depolama ile karşılaştır; 1 GB’lık dosya gönder | Toplam, telefonun kutusundaki boyuttur; boş yer bir dakika içinde güncellenir |
| C91 | Ayarlar › Dil’den sırayla altı yeni dili seç; bir de Android’in kendi uygulama dili ayarından | Fenpo hemen o dilde açılır, iki ayar aynı şeyi gösterir; bildirimler, widget ve hızlı ayar düğmeleri de o dilde, taşan yazı yok |
| C92 | Ekran paylaşırken Wi‑Fi’yi modemden bir an kes ya da telefonda kapatıp aç (12 saniyeden kısa) | Görüntü durur ve kendiliğinden sürer; onay yeniden sorulmaz, PC “koptu” demez |
| C93 | Büyük bir dosya giderken telefonu iki Wi‑Fi ağı ya da Wi‑Fi ile USB kablosu arasında geçir | Aktarım birkaç saniyede kaldığı yerden sürer, dosya bozulmaz |
| C94 | Bağlantı yokken pano gönder, bildirimi kapat, not yaz; 10 saniye içinde Wi‑Fi’yi geri getir | Hepsi bir kez ulaşır, ikinci kez gelmez; sığanlar hemen Bluetooth’tan gider |
| C95 | Dokunmatik yüzeyde sürüklerken Wi‑Fi’yi kes, geri getir | PC’de basılı tuş kalmaz, kesikken yapılan tıklar sonradan gelmez |
| C96 | Wi‑Fi’yi 20 saniye kapalı tut; PC’de Fenpo’yu kapatıp aç; telefondan bağlantıyı kes | İlk ikisinde yeni oturum başlar ve her şey yeniden eşitlenir; kesince PC beklemeden “bağlı değil” der |
| C97 | Bir gün kullan, pil ekranına bak | Yeni ağ aramak pili belirgin yemez |
| C98 | PC’de bir sayfa ve bir YouTube videosu aç, telefonda PC sekmesine geç, “Burada sürdür”e dokun; sekmeden çıkıp dön | Kart sayfanın adını, tarayıcıyı ve videonun yerini gösterir; telefon onu açar, video aynı yerden sürer |
| C99 | PC’de gizli pencere aç; PC’de bu özelliği kapat; “PC’deki sayfa” hızlı ayar düğmesini telefon kilitliyken de dene | Kart çıkmaz; düğme nedenini söyler, kilitliyken önce kilit açılır |
| C100 | Ayarlar › PC’de sürdür’ü ve erişilebilirlik hizmetini aç; Chrome, Samsung Internet, Firefox, Edge, Brave, Opera’da bir sayfa varken PC’den sor. Sayfayı aşağı kaydırıp adres çubuğu gizliyken de sor | PC doğru adresi ve başlığı alır. **Bilinmeyen:** Samsung ve Firefox yalnız alan adını gösteriyor olabilir; adres çubuğu gizliyken “sayfa yok” çıkabilir |
| C101 | Aynı tarayıcılarda gizli sekme öndeyken, sonra gizli sekme arkada açıkken normal sekmede sor; Türkçe ve İngilizce | Gizliyken adres hiç gitmez. Chrome ve Firefox’ta arkada gizli sekme varken de “gizli pencere” denir, bu bilerek böyle |
| C102 | Telefonda tarayıcıda YouTube videosu oynatırken PC’den sor; YouTube uygulamasındayken, ana ekrandayken ve telefon kilitliyken sor | İlkinde video aynı yerden açılır; ötekilerde PC “açık sayfa yok” der |
| C103 | Web kamerası açıkken PC’den ve telefondaki “4K” düğmesinden 4K’ya geç, 1080’e dön; ön kameraya çevir, geri dön | Yeni dokunuş ve yeni bağlantı gerekmez, görüntü en çok bir iki saniye durur; ön kamera 4K veremiyorsa 1080 olur, arkaya dönünce 4K geri gelir. Uzaktaki yazılar 1080’den belirgin net |
| C104 | 4K’da 20 dakika bırak, telefonu ısıt; PC’de ve telefonda ne yazdığına bak, soğuyunca bekle | “Telefon ısındı” görünür ve görüntü 1080’e iner, kopmaz; soğuyunca 4K kendiliğinden döner |
| C105 | 4K’da telefonu dik ve yatay tut, 0,5’e yakınlaştır, kamera ekranını kapatıp aç; zayıf Wi‑Fi’da dene | Görüntü düz ve doğru oranda; geniş mercek 4K veremiyorsa dik tutuşta görüş alanı daralır. Zayıf ağda bit hızı 10 Mbps’e kadar iner |
| C106 | 4K’sı olmayan ya da kodlayıcısı yetmeyen bir telefonda kamerayı aç | “4K” düğmesi ne telefonda ne PC’de çıkar |
| C107 | Ana ekranda Fotoğraf gönder’e dokun; bir fotoğrafı hızlı, yavaş, eğik ve yana fırlat; yavaşça çekip bırak | Hızlısı parmağın yönünde ekrandan çıkar, PC’de aynı yerden ve açıdan girer; yavaş bırakılan yerine döner, yana kaydırınca sıradaki fotoğraf gelir. Fotoğraf PC’nin indirme klasöründe tam boyuyla durur |
| C108 | Dik çekilmiş, yan çekilmiş, HEIC ve ekran görüntüsü olan fotoğrafları fırlat; PC’nin eski Fenpo’suna fırlat | Ön izleme düz durur; eski PC’de yalnız olağan aktarım görünür |
| C109 | Animasyonları kaldır açıkken ve TalkBack açıkken kartın “Gönder” düğmesini kullan; Wi‑Fi kapalıyken fırlat | Hareket olmadan gider; Wi‑Fi yokken neden gitmediği söylenir ve kart yerine döner |
| C110 | Fotoğraf iznini hiç verme, yalnız bazı fotoğraflara ver, sonra hepsine ver; galeriden video ve birkaç fotoğraf seç | İzin yokken de “Galeriden seç” çalışır; “Daha fazlasına izin ver” Android’in seçimini yeniden açar |
| C111 | PC’de uzaktan kontrol kapalıyken PC sekmesinde **Uzaktan kontrol**’e dokun; bilgisayarda bir kere **Şimdi değil**, bir kere **İzin ver** de, bir kere 1 dakika bekle, bir kere soru dururken telefonda kapat | Satır PC kartının altında hep durur; evet deyince görüntü yeniden dokunmadan gelir, hayırda telefon PC’nin izin vermediğini söyler, kapatınca PC’deki soru kaybolur | |
| C112 | PC’nin ekranını aç, bilgisayarda video oynat, pencere sürükle; aynısını Tailscale üzerinden ve zayıf Wi-Fi’da yap | Görüntü akıcıdır, takılınca geriden gelmez, bozuk kare kalmaz; PC kaydında “go as datagrams” yazar | |
| C113 | Tablette (yatay, dikey ve iki uygulama yan yana) bütün sekmeler; Ayarlar'da bir satırdan ötekine geçin, geri basın, sekme değiştirin; aynısını yan çevrilmiş telefonda yapın | Sekmeler solda, hiçbir şey kesilmez ve üst üste binmez; açık satır işaretli kalır, geri basınca yalnız sağdaki sayfa kapanır | |
| C114 | PC’nin ekranında bir pencereyi ve bir metin seçimini basılı tutup sürükle; üstteki imleç düğmesini aç, imleci oynat, dokun, iki parmakla dokun, sürükle; görüntüyü büyütüp imleci kenara götür | Dokunuş dokunulan yere, imleç düğmesi açıkken imlecin olduğu yere tıklar; büyütülmüş görüntü imleci izler; parmak kalkınca düğme basılı kalmaz | |
| C115 | Klavyede Ctrl’ye dokunup “c” yaz; Shift ve sağ ok; Kısayollar’ın her satırı; F5; Türkçe harfler | Ctrl, Alt ve Shift bir tuş boyunca basılı kalır, sonra söner; kısayollar Windows’taki işini yapar; “c” alanda kalmaz | |
| C116 | PC’yi QR koduyla eşle, her adımda bekle; hepsi bitince ekrana bak | Süren adımda dönen gösterge, altta ilerleme çubuğu ve ne kadar süreceği yazar; bitince başlık “Eşleme tamam”, altta **Bitir** | |
| C117 | Wi-Fi bağlandıktan sonra, Bluetooth adımı sürerken geri bas ve **Çık**’a dokun; ana ekrandan **Eşlemeyi tamamla** | Çıkmadan önce sorar; dönünce kod yeniden okutulmaz, Bluetooth adımından sürer | |
| C118 | PC’de telefonu, sonra tableti ekranın üstüne ve altına koy; fareyi o kenardan geçir, dik ve yatay tutarken dene, aynı kenardan geri çık | İmleç karşı kenardan aynı hizada girer; yalnız girdiği kenardan çıkar, fare PC’de aynı yerde sürer | |
| C119 | Android 13+ telefonu veya tableti, adı küçük harfli bir PC ile (ör. `bugra-pc`, Bluetooth’ta `BUGRA-PC`) eşleştir | "Bu bilgisayarı tanı" adımında sistem penceresi PC’yi bulur; bulamayıp pencere 15 saniyeden sonra kapatılırsa ikinci deneme adına bakmadan arar | |
| C120 | İki Android telefonda: birinde Ayarlar › Bu telefonu paylaş’ı aç, diğerinde ana ekrandaki artıyla kodu okut | Kodu gösteren telefon adıyla sorar; onaylayınca ikisi de bağlı görünür, Bluetooth adımı çıkmaz | |
| C121 | Diğer telefondan **Uzaktan kontrol**; dokun, kaydır, yaz, Geri ve Ana ekran düğmelerini kullan, paylaşılan telefonu döndür | İlk seferde paylaşılan telefon Android’in iznini ister; sonra görüntü gelir, her şey karşıda olur, yazı seçili alana girer | |
| C122 | Ekran izni verilmişken paylaşılan telefonu kilitle (Android 15+ ve daha eskisi), sonra yeniden bağlan | Android 15+’ta izin biter ve telefon yeniden sorar; eskisinde ekran uyanır | |
| C123 | İki yönde pano ve büyük dosya; dosya giderken Wi‑Fi’yi kapatıp aç | Ulaşır, listede PC değil telefonun adı yazar, yarıda kalan sürer | |
| C124 | İki telefonda da VPN (ör. Tailscale) varken diğerini mobil ağdan kullan, bir gece bekleyip yeniden dene | VPN adresinden bağlanır; servis ayakta kalır, pil tüketimi kabul edilebilir | |
| C125 | Klavyeli bir tablette PC’nin ekranını aç; klavye düğmesine dokunmadan yaz (Türkçe harfler, AltGr+Q, Caps Lock), Ctrl+C/V, Shift+ok, basılı tutulan silme ve ok, Alt+F4, F5, Esc dene; Ctrl basılıyken sayfadan çık | Yazı ve tuşlar doğrudan PC’ye gider, basılı tuş tekrarlar, çıkınca PC’de hiçbir tuş basılı kalmaz. Android 16 QPR2’den beri Alt+Tab ve Windows tuşu da PC’ye gider, eskisinde Android’in kendisinde kalır | |
| C126 | Aynı sayfada takılı fareyi ve klavyenin dokunmatik yüzeyini kullan: gezdir, tıkla, çift tıkla, sağ ve orta tık, metin seç, pencere sürükle, tekerlek, Ctrl+tekerlek, yandaki geri düğmesi, iki parmakla kaydır ve aç | PC’nin imleci fareyi izler ve tek imleç görünür, her düğme basıldığı sürece basılıdır, kaydırma yönü Android’dekiyle aynıdır, iki parmağı açmak görüntüyü büyütür; parmakla dokunmak eskisi gibidir | |
| C127 | PC’nin ekranını tablette ve telefonda aç (PC’de 1.0.18); büyüt | Görüntü PC ekranının kendi çözünürlüğündedir, yazılar büyütünce de nettir; çözücüsü yetmeyen telefonda 1920 kalır ve açılır | |
| C128 | PC’nin ekranında bir ve iki parmakla, sonra klavyenin dokunmatik yüzeyiyle yavaş kaydır ve savur; kayarken dokun | İçerik parmağın altında kalır, savurunca yavaşlayarak durur, dokununca hemen durur; büyütülmüşken tek parmak görüntüyü gezdirir. Dokunmatik yüzeyde iki parmakla dikey ve yatay savurmak da kaymayı sürdürür, parmakları yeniden koymak durdurur | |
| C129 | Fareyi PC’nin ekranında gezdir, sonra parmakla dokun ve yeniden fareye geç | İmleç fareyi gecikmeden izler, yazı alanında ve bağlantıda biçimi değişir, hiçbir an iki imleç kalmaz; eski PC’de imleç görüntüdedir | |
| C130 | Tablet bir süre boşta durduktan sonra PC’nin ekranını aç, kapatıp yeniden aç; sonra pil tasarrufuyla dene | PC’nin kaydındaki “Encoding the screen” her seferinde “up to 120” yazar (120 Hz ve üstü ekranda), pil tasarrufunda ekranın o anki hızı | |

### Sonuçlar (16 Ekim, Galaxy S10+ SM-G975F, Android 12 / API 31, One UI; PC'de S4 PeripheralSpike, MediaTek adaptör)

Debug derlemesindeki "BLE probe" ile, ürün sınıfları doğrudan sürülerek (S5 sunucusu Defender yüzünden çalışmadığı için gerçek eşleşme yerine test anahtarıyla).

| # | Sonuç |
|---|---|
| A1 | **İlişki çalışıyor.** CDM penceresi PC'yi Fenpo servis UUID'siyle buldu ve **"BUGRAKOSEN"** adıyla gösterdi: Windows reklama bilgisayar adını koyuyor (S4'ün açık sorusu). Samsung metni: "Fenpo uygulaması BUGRAKOSEN cihazınızı yönetebilsin mi?". Kaydedilen adres `73:05:…` **çözülebilir özel adres** (dönen). **Varlık çalışıyor:** gözlem başlayınca "PC appeared" 1 saniyede geldi, `connectedDevice` servisi ön planda başladı ve `autoConnect` 9 saniyede bağlandı. **Denenemeyen:** "kayboldu" olayı ve uygulama süreci ölüyken uyanma; PC spike'ı ikinci çalıştırmadan itibaren reklamı `Aborted` durumunda bıraktı (Windows tarafı, S4'e not), PC görünmez olunca test anlamsızlaştı. Adres dönünce (Windows'ta yaklaşık 15 dakika) varlığın sürmesi de uzun bir denemeyle bakılacak. |
| A2 | **Çalışıyor.** Bağ, şifreli CCCD yazmasıyla **pencere çıkmadan** (Just Works) 12 saniyede kuruldu; Android ayrıca PC'nin kimlik adresini (`CC:47:…`) bağladı. MTU **517**, PC tarafında `maxNotification` 514. `rx`'e yanıtsız yazma PC'ye ulaştı, yazma geri çağrısı geldi; PC'nin `tx` bildirimi geldi (Android 12'nin eski geri çağrısıyla). RSSI masada **−43…−47 dBm**. Şifreli `Hello` 119 bayt tek parça gitti; sayaç 1 → 2 → 3 ilerledi, yeniden başlatmada geri gitmedi. |
| Ek | **Klasik bağ da oluştu (CTKD).** LE bağından sonra telefon PC'yi klasik Bluetooth'ta da bağlı gösterdi ve **HEADSET ile A2DP bağlantı politikasını kendiliğinden açtı**: telefonun sesi ve aramaları istenmeden PC'ye gidebilir. HFP için iyi haber (aramalar için ayrıca Windows eşleşmesi gerekmeyebilir), A2DP için istenmeyen bir yan etki. Fenpo bu politikaları değiştiremiyor (`BLUETOOTH_PRIVILEGED`); Windows tarafında A2DP sink'in kapatılması veya kullanıcıya söylenmesi gerekiyor. |
| Ek | **Bağlantı canlı ama servis yok.** PC servisi kaldırınca Windows "Service Changed" gönderdi, telefon yeniden bağlandı ve Android önbellekteki GATT tablosuyla kanalı "hazır" saydı; arkada dinleyen yoktu. Bu yüzden bağlantı servisi, PC `Hello` ile cevap verdikten sonra her 30 saniyede `Ping` atıyor, 10 saniyede `Pong` gelmezse yeniden bağlanıyor (`Heartbeat`). Servis geri gelince "Service Changed" ile yeniden keşif ve abonelik doğru çalıştı. |
| Ek | Samsung'un yazı tipi Roboto'dan uzun: hızlı işlem kutucuklarında ikinci satırın alt kısmı kesildi (ekran görüntüsü testleri bunu yakalamadı). Kutucuklar artık metne göre uzuyor. |
| A3 | **Çalışıyor (telefon tarafı).** Keystore anahtarı (P-256, `DIGEST_NONE`) Galaxy S10+ Android 12'de Conscrypt ile TLS 1.3 istemci sertifikası olarak el sıkıştı (instrumented test 3/3). Windows oturumu Keystore biçimindeki sertifikanın Schannel'la eşleştiğini kendi testiyle gösterdi; bcpkix gerekmiyor. Test sertifikaları Android 12'nin okuyabildiği eski PKCS#12 biçiminde (`keytool -J-Dkeystore.pkcs12.legacy`). |
| A1 (devam) | Varlık olayları iki yönde geldi: "kayboldu" ve 17 dakika sonra "geldi", ardından otomatik bağlantı. Adres ilişkiden 30+ dakika sonra da tuttu (bağ sayesinde dönen adres çözülüyor). Süreç ölüyken uyanma hâlâ ayrıca denenecek. |
| Ek | `bluetooth.profile.*` sistem özellikleri Samsung'da boş: MAP/PBAP desteği bu yolla okunamıyor, Windows'tan SDP sorgusuyla bakılacak (A4). |
| A4 (ilk veri) | Gerçek eşleşme sırasında PC'nin MAP istemcisi Galaxy S10+'a bağlandı ("Message access connected", en büyük paket 65534; Windows oturumu, 16 Ekim 14:35). Bu Samsung'da MAP sunucusu var. Mesaj okuma ve gönderme henüz denenmedi. |

### Gerçek eşleşme (16 Ekim, Windows Fenpo `9f897f9` ↔ Galaxy S10+)

Windows'taki Fenpo'nun QR ekranından baştan sona: QR → TLS 1.3 (sabitlenmiş PC sertifikası, Keystore istemci sertifikası) → `PairingRequest`/`PairingResult` → iki yönlü `Hello` → CDM ilişkisi → bağ → BLE üzerinden şifreli `Hello` ve PC'nin `PcStatus`'u. Kalp atışı `Pong`'ları geliyor. Windows oturumu kendi tarafında doğruladı.

| Bulgu | Ne yapıldı |
|---|---|
| QR Android 12'de "Bu bir Fenpo kodu değil" dedi. `URLDecoder.decode(String, Charset)` API 33'te geldi; API 31'de `NoSuchMethodError` `runCatching` içinde yutulup "bozuk kod" sayıldı. | `decode(value, "UTF-8")` kullanılıyor, sadece `IllegalArgumentException` yakalanıyor. Windows'un gösterdiği kodun biçimiyle birim testi eklendi. JVM modülleri (`core:pairing`, `core:transport`) Android API düzeyine göre lint'ten geçmiyor; ayrıca bir API imza denetimi düşünülecek. |
| Okunan ama alanı bozuk kod da "Fenpo kodu değil" diyordu. | Ayrı ipucu: "Kod tam okunamadı…". Reddedilen kod log'a alan adlarıyla düşüyor; `id`, `n`, `fp`, `t` değerleri maskeli. |
| PC bağı kaybetti (anahtar yok, 0x06); Android de bağı sildi, kayıtlı dönen adres artık çözülmedi ve bağlantı 133 ile düştü. | "Yeniden dene" Bluetooth adımında ilişkiyi baştan kuruyor; adresi farklı eski ilişki bırakılıyor. |
| İzinler ekranındaki "Bildirim erişimi" satırı açılamıyordu: henüz `NotificationListenerService` yok, sistem listesinde Fenpo çıkmıyor. | Satır Aşama D'ye (bildirim aynalama) kadar gizli (`AppPermission.shown`). |
| Samsung yazı tipinde izin düğmesinin metni kesildi. | Düğme yüksekliği metne göre uzuyor (`heightIn(min = 32.dp)`). |

**Wi‑Fi kanalı (16 Ekim 15:00, Windows Fenpo `7396bc3`):** saklı adres `192.168.1.14:53113` ilk denemede TLS 1.3 ile açıldı, PC `Hello` verdi, `DeviceState` (%44, şarjda) Wi‑Fi'den gitti; 2 saniye sonra BLE yolu da açıldı, bildirim "Bağlı, Bluetooth ve Wi‑Fi". Telefonun Wi‑Fi'si kapatılınca bağlantı hemen kapandı, `DeviceState` BLE'ye geçti, bildirim "Bağlı, Bluetooth" oldu; Wi‑Fi açılınca 5 saniyede yeniden bağlandı. **Denenmedi:** DNS-SD yedeği (saklı adres çalıştığı için gerekmedi), `ERROR_CODE_NOT_PAIRED`, Android 17'de yerel ağ izni, PC'nin `DeviceState.addresses` göndermesi (Windows'ta henüz yok).

Süreç ölüyken uyanma §22'de denendi.

## 22. Aşama D (uygulandı, 16 Ekim)

Hepsi protokole göre yazıldı ve birim testleriyle doğrulandı. **Windows tarafı bunları henüz sunmuyor**: PC'nin `Hello`'su sadece `CAPABILITY_DEVICE_STATE` veriyor, bu yüzden telefon diğer mesajları göndermiyor; uçtan uca cihaz denemesi Windows'taki karşılıklar gelince yapılacak. Telefon `Hello`'da `DEVICE_STATE`, `CLIPBOARD`, `OPEN_URL`, `RING`, `LOCK_PC`, `FILE_TRANSFER` ve `NOTIFICATION_MIRROR` sunuyor.

| Özellik | Telefonda | Not |
|---|---|---|
| Mesajlaşma katmanı | `PcMessenger`: özellik mesajları Wi‑Fi açıksa Wi‑Fi'den, yoksa BLE'den; PC yeteneği sunmuyorsa gönderilmez. BLE'ye sığmayan mesaj Wi‑Fi bekler. | |
| Pano (§8) | PC'den gelen metin, bağlantı ve PNG/JPEG panoya kendiliğinden yazılır ("PC'den panoya alındı"). Telefondan PC'ye: Hızlı Ayarlar kutucuğu, kalıcı bildirimdeki "Panoyu gönder", ana ekran kutucuğu; üçü de odak alan görünmez aktiviteyi açar. `ClipboardRequest`'e `ERROR_CODE_UNSUPPORTED` döner (Android arka planda okutmuyor). "Pano paylaşımı" kapalıysa iki yön de durur. | |
| Telefonu çaldır | `RingDevice`: alarm sesi, alarm ses düzeyi tam, titreşim, "Durdur"lu bildirim, 1 dakikada kendiliğinden durur. | Rahatsız Etmeyin'de alarmlar engellenmemişse çalar. |
| PC'yi kilitle | Hızlı Ayarlar kutucuğu ve kalıcı bildirim. | |
| Bağlantılar | PC'den gelen `OpenUrl` dokununca açılan bildirim olur (arka planda tarayıcı açılamıyor); sadece http/https. Paylaşım menüsünde "PC'de aç" paylaşılan metindeki ilk bağlantıyı PC'de açar. | Belgeyi PC'de açmak için protokolde "aktarımdan sonra aç" alanı yok; şimdilik sadece bağlantılar. |
| Dosya aktarımı (§9) | Veri bağlantısını her iki yönde telefon açar (protokol `c5e2cde`). Gönderme: paylaşım menüsü "PC'ye gönder" (tek ve çoklu), doğrudan paylaşım kısayolu (PC'nin adı kişilerin yanında), ana ekran "Fotoğraf gönder" (fotoğraf seçici). Alma: Wi‑Fi açık ve yer varsa kabul, `Download/Fenpo`'ya MediaStore ile (izinsiz), varsa SHA-256 denetimi, yarım dosyalar silinir. İlerleme bildirimi ve İptal; Aktarımlar sekmesinde süren aktarımlar ve geçmiş. | Tasarımda Aktarımlar ekranı yok; ana ekrandaki "Son aktarılanlar" satırları kullanıldı. Live Update ve `ProgressStyle` (API 36) henüz yok, standart ilerleme çubuğu. |
| Bildirim aynalama (§6) | `NotificationListenerService` → her `Hello`'dan sonra anlık görüntü (`pre_existing`, `NotificationSnapshotDone`; Wi‑Fi açıkken BLE'de atlanır), sonra ekleme, güncelleme, kaldırma; `seq` zamana dayalı (µs), süreç yeniden başlasa da geri gitmez. Kapatma, eylem ve yazılı yanıt (`RemoteInput`), uygulama simgesi isteği. BLE'de büyük simge düşer, metin kısalır. Ayarlar'da uygulama başına seçim ("PC'den yanıtlanır", "Sadece gösterilir", "Kapalı") ve "Yeni uygulamalar da gönderilsin". | Protokol önerisi `aedd2c0` + `bfd7921` (Windows incelemesiyle kategori, anlık görüntü sınırı, `seq`); `main`'e Buğra'nın onayıyla girer. Android 15'in OTP sansürünü tespit edemiyoruz: `content_hidden` şimdilik hep `false`, A5'te bakılacak. |
| Rahatsız Etmeyin | "Rahatsız etmeyin'i eşitle" kapalıysa `DeviceState.focus_active` gönderilmez. | |
| Şu an çalıyor | `MediaBridge`: bildirim erişimi sayesinde `MediaSessionManager` ile etkin medya oturumu okunur; parça, çalma durumu ya da ses düzeyi değişince `MediaState`, kapak sadece Wi‑Fi'de. PC'nin `MediaCommand`'ı (çal, duraklat, sonraki, önceki, sar, ses) uygulanır. | Protokol `faf81f1`, Windows incelemesi ve Buğra'nın onayı bekleniyor. |
| Yakınlık kilidi | Telefon PC'yi BLE bağlantısında ölçer, `DeviceState.ble_rssi_dbm` 4 dB değişince ya da 30 saniyede bir gider. | Aynı protokol commit'i. Eşik ve kilit kararı PC'de. |
| Hassas pano | Şifre yöneticisinin `IS_SENSITIVE` işaretli kopyası `sensitive` gider; PC'den gelen hassas içerik panoya işaretli yazılır, bildirimde ve ana ekranda "Gizli içerik" görünür. | Aynı protokol commit'i. |

**Uçtan uca (16 Ekim 16:15–17:03, Galaxy S10+ ↔ Windows Fenpo, Wi‑Fi ve BLE açık):**

| Deneme | Sonuç |
|---|---|
| PC'nin `Hello`'su | `DEVICE_STATE`, `CLIPBOARD`, `OPEN_URL`, `RING`, `LOCK_PC`, `FILE_TRANSFER` sunuyor; iki yolda da cevap geliyor. |
| PC → telefon | Pano (metin, görsel), telefonu çaldırma, dosya (`Download/Fenpo`), `DeviceState.addresses`: **geçti**. |
| Telefon → PC | Pano (bildirim düğmesi, metin ve görsel), "PC'de aç" (Chrome'dan, PC'de varsayılan tarayıcı açıldı), "PC'yi kilitle" (kalıcı bildirim), dosya (fotoğraf seçici ve Galeri): **geçti**. |
| Galeri paylaşımı ilk denemede düştü | Telefon veri bağlantısını son bayttan hemen sonra kapatıyordu; PC'nin TLS 1.3 oturum biletleri okunmadığı için Android TCP RST gönderdi, PC son baytları kaybetti. Telefon artık bağlantıyı boşaltıp PC'nin `COMPLETED`'ından sonra kapatıyor; protokol notu Windows'ta `2194f63`. Ayrıca boru veren sağlayıcılar önce önbelleğe kopyalanıyor. |
| PC adres listesi | 169.254 (Tailscale) ve Hyper‑V adresleri önce geliyordu, her biri 5 saniye kaybettiriyordu. PC listeyi düzeltti; telefon da kendi alt ağını öne alıyor. |
| Medya | Bildirim erişimi açıkken YouTube Music oturumu okundu. PC henüz `MEDIA` sunmuyor. |

**Süreç ölüyken uyanma (16 Ekim 17:07–17:08):** PC 40 saniye kapatıldı, telefon "PC kayboldu" deyip servisi kapattı, uygulama süreci `am crash` ile öldürüldü. Android süreci bildirim dinleyicisi için 1 saniyede yeniden başlattı (dinleyici bağlıyken süreç `am kill` ile de ölmüyor; pratikte hep ayakta). PC dönünce CDM "göründü" olayını yeni sürece verdi, bağlantı servisi başladı ve PC'nin `Hello`'su 0,6 saniyede Wi‑Fi'den geldi, BLE 2 saniye sonra açıldı: **geçti**. Bildirim erişimi verilmemiş bir telefonda sürecin gerçekten ölü olduğu durum ayrıca denenecek.

Kurulumdan sonraki "Paired with" kayıtları QR'ın elle yeniden okutulmasından; uygulama kendiliğinden eşleşmiyor.

**Kamera ve ekran yansıtma (16 Ekim, protokol `636f7d4` + `ef35a40`, Buğra'nın onayını bekliyor):**

| Özellik | Telefonda | Not |
|---|---|---|
| Ortak | `core:media`: yüzey girişli H.264 kodlayıcı (Annex-B, Main, B-kare yok, CBR, 2 sn GOP, istekle anahtar kare, her anahtar kareden önce codec config), PCM 48 kHz ya da AAC-LC ses, görüntü bağlantısı (telefon açar, ilk çerçeve `MediaStreamOpen`), geride kalınca bir sonraki anahtar kareye kadar görüntü atılır ve bit hızı düşer (6 Mbps hedef, 1,5 taban). | PC'nin çözebildikleri `accepted` listesinden seçilir. |
| Web kamerası | PC `CameraStart` gönderince "Kamerayı başlat" bildirimi (`WAITING_FOR_TAP`), dokununca kamera ekranı ve `camera` FGS'si; tasarımdaki ekran: "Canlı: Teams", Wi‑Fi, 0,5/1×/2, Ortala, Mikrofon, Çevir, Ekranı karart. Ayarlar iki yönde eşitlenir. Mikrofon PC kabul ederse gider. | **Cihazda denenmedi:** Windows'ta Fenpo Kamera yok. Görüntü sensör yönünde gider; telefon yatay standdayken düz. Dikey tutuşta döndürme için ayrı bir GL adımı gerekir. "Teams'te canlı" yerine "Canlı: Teams" (Türkçe ek uygulama adına göre değişiyor). |
| Ekran yansıtma | PC `ScreenStart` gönderince "Ekranı paylaş" bildirimi (`WAITING_FOR_CONSENT`), Android'in onayı, `mediaProjection` FGS'si, VirtualDisplay → kodlayıcı; uzun kenar en fazla 1920; döndürmede aynı bağlantıda yeni boyut ve anahtar kare; kilitlenince `PAUSED_LOCKED`; istenirse telefonun sesi (playback capture). | **Cihazda denenmedi:** Windows tarafı yok. |
| PC'den kontrol | `FenpoAccessibilityService` (`isAccessibilityTool=false`): dokunma, uzun basma, kaydırma, Geri/Ana ekran/Son uygulamalar/Bildirimler, odaktaki alana yazma. Aralık 2026'dan beri ekran paylaşılmadan da çalışır: PC'nin faresi kenardan telefona geçince imleci çizer ve klavyesini uygular (§23). Kapalıyken `ScreenInput` `UNSUPPORTED` ile cevaplanır; PC kontrol isterse paylaşım bildiriminde "Kontrole izin ver" düğmesi erişilebilirlik ayarını açar. | İzinler ekranına eklenmedi: kontrol istemeyen için sürekli "eksik izin" olurdu. Mağaza dışı kurulumda Android 13+ kısıtlanmış ayar adımı gerekir. |

**Akşam eklenenler (16 Ekim):**

| Özellik | Telefonda | Durum |
|---|---|---|
| Ekran görüntülerini gönder | Ayar açıkken yeni ekran görüntüsü dosya aktarımıyla PC'ye gider; anahtar açılınca fotoğraf izni istenir, izin yoksa anahtar kapalı görünür. | **Geçti** (22:14, alındıktan 0,1 sn sonra aktarım tamamlandı). İlk denemede ayar izin sorulmadan önceki bir sürümden açık kalmıştı: anahtar açık görünüyor, hiçbir şey gitmiyordu; düzeltildi. |
| Kamera döndürme | Kamera servisi `SurfaceTexture` dönüşümüne sensör dönüşünü (ön lenste aynayı da) zaten koyuyor; GL adımı dönüşü bu matristen okur, resmi kendi oranında çizer, yalnız tutuş yönü kadar döndürür, ön lensin aynasını kaldırır. Lens değişince dönüş yeniden hesaplanır. | **Geçti** (21:54, ön ve arka lens, dikey). İlk sürüm sensör dönüşünü ikinci kez uyguluyordu: PC'de görüntü yan ve sünük geliyordu. Yatay tutuş ayrıca denenmedi. |
| Dikey tutuşta görüş alanı | Dikeyde yatay kareye kırpma yaklaşık 1,8 kat yakınlaştırıyor. S10+'da ana lens 1×'in altına inmiyor (`zoomRatioRange` 1–8); uygulamalara açık 1,8 mm ultra geniş lense (kamera 2, ana lensten 1,96 kat geniş) geçilir, yakınlaştırma ana lens ölçeğinde kalır ve 0,5 seçeneği çıkar. Aynı anda tek kamera açılır. | **Geçti** (21:54). Hızlı lens değişiminde iki kamera birden açılıp "Camera error 2" veriyordu; düzeltildi. |
| Kamera gecikmesi | Telefonda çekimden gönderime 130–160 ms, 30 fps, kayıp yok; `WIFI_MODE_FULL_LOW_LATENCY` ve 5 saniyede bir akış özeti (`FenpoMedia`). | **Geçti**: 3 saniyelik gecikme PC oynatıcısındaydı, Windows düzeltti; Buğra: "neredeyse realtime". |
| Ekran yansıtma ve PC'den kontrol | Erişilebilirlik hizmetini Buğra açtı. | **Geçti** (21:58–22:00): yaklaşık 35 fps, kayıp yok, yakalamadan gönderime 41 ms; dokunma, kaydırma ve yazma çalıştı. |
| Web kamerası uçtan uca | 21:05:42–21:06:12 akış PC'ye gitti, çözücü hatası yok. | **Geçti** (PC tarafındaki kuyruk hatası düzeltildikten sonra). |
| PC sekmesi | PC'nin `MediaState`'i ("PC'de çalıyor": önceki, oynat/duraklat, sonraki, ses), PC'yi çaldır, kilitle, pano. | Medya kontrolü **geçti** (16 Ekim akşamı): kart, önceki, oynat/duraklat, sonraki, ses. PC'yi çaldırma da **geçti**. |
| SMS (MAP'siz telefonlar) | `messages.proto` (`5e454cb`), `SmsBridge`; `MESSAGES` ayar ve izinle sunulur. | S10+'da MAP olduğu için PC MAP'i tercih ediyor; onay bekliyor. |
| Fare, klavye, sunum kumandası | `pc_input.proto` (`b49f148`, `de07378`), `feature:remote`. | **Geçti** (16 Ekim akşamı): imleç, tık, sağ tık, iki parmakla kaydırma, tuşlar, Türkçe yazma ve silme; sunumda başlat, sonraki, önceki, siyah ekran, bitir, lazer işaretçi ve ekranı açık tutma. İlk sürümdeki donma (ANR) düzeltilmişti. Basılı tutup sürükleme çalışmadı: duran parmağın küçük hareketleri 450 ms'lik sayacı her seferinde baştan başlatıyordu; sayaç artık dokunuştan sayılıyor ve sürükleme başlayınca telefon titriyor; düzeltmeden sonra **geçti**. |

**Kalan özellikler (16 Ekim gecesi, protokol `a8d0d98`, telefonda `194f4c7`):**

| Özellik | Telefonda | Durum |
|---|---|---|
| PC'den bildirimler | Her `PcNotification` "PC'den bildirimler" kanalında yerel bildirim olur, PC uygulamasına göre gruplanır, `PcNotificationRemoved` ile kalkar. Simge uygulama başına önbellekte durur; BLE'den gelen bildirim de simgesini gösterir. Ayarlar > Özellikler'de "PC'den bildirimler" kapalıyken yetenek sunulmaz ve gelenler gösterilmez. Fenpo'nun kendi bildirimleri PC'ye aynalanmadığı için döngü olmaz. | **Geçti** (17 Ekim, Buğra'nın denemesi; telefon USB'ye bağlı olmadığı için kayıtlar görülmedi). |
| PC'nin paylaşılan klasörleri | `PcDocumentsProvider` (`${applicationId}.pcfolders`): kök PC'nin adıyla dosya seçicide ve Dosyalar'da görünür. Listeleme, önizleme, yeniden adlandırma, silme ve klasör oluşturma Wi‑Fi'de cevap bekleyen istekler (`PcMessenger.request`; cevap gönderim bitmeden gelse de kaybolmaz). Okunan dosya `FileFetch` ile önbelleğe iner (sürüm başına bir kopya), yazılan dosya uygulama kapatınca `destination_path` ile klasörüne yüklenir. `FolderChanged` o klasörü yeniler. Paylaşılan klasörlerin kendisi telefondan silinmez ve adı değişmez. | **Geçti** (17 Ekim, Buğra'nın denemesi; kayıtlar görülmedi). Var olan bir dosyayı düzenleyip kaydetmek PC'de " (2)" ekli yeni bir kopya oluşturur (protokol böyle). |
| Fotoğraflar PC'de | MediaStore'dan fotoğraf ve videolar, çekim tarihine göre yeniden eskiye, sayfa en fazla 200; küçük resim en fazla 60 kimlik, ≤512 px JPEG; asıllar PC'nin `transfer_id`'siyle tek aktarımda. Liste ve küçük resim sadece Wi‑Fi'de (BLE'de `BUSY`). Erişim: `FULL`, Android 14+ kısmi izinde `LIMITED`, izinsiz `DENIED`. Ayarlar'daki anahtar fotoğraf ve video iznini ister; izin yoksa kapalı görünür. | **Geçti** (17 Ekim, Buğra'nın denemesi; kayıtlar görülmedi). Çekim tarihi olmayan öğeler ilk sayfada görünür, sonraki sayfalara girmez. |
| Hotspot | Ayarlar > Hotspot: ağ adı ve şifre (en az 8 karakter) Keystore anahtarıyla şifreli saklanır; her `Hello`'dan sonra ve değişince `HotspotInfo` gider, kaldırılınca `cleared`. `HotspotRequest`'e kayıt varsa hotspot ayarlarını açan bildirim ve `ASKED_USER`, yoksa `NOT_SET_UP`. Hotspot ekranının herkese açık bir eylemi yok: `android.settings.TETHER_SETTINGS` varsa o, yoksa kablosuz ağ ayarları açılır. Hotspot'un açık olduğu bilinemediği için `ON` gönderilmez. | Ekran iki temada ve iki dilde testli. **Geçti** (17 Ekim, Buğra'nın denemesi; kayıtlar görülmedi). |
| Ekran yansıtmada telefonun sesi | PC `ScreenStart.audio` ile sadece `PCM_S16LE` kabul ediyor; telefon 48 kHz mono PCM'i playback capture ile gönderir (medya, oyun ve bilinmeyen kullanım). Onay ekranından önce ses kaydı izni istenir. | **Geçti** (17 Ekim, Buğra'nın denemesi; kayıtlar görülmedi). |
| A6 (kamera, ekran kapalı) | Kamera yayını `camera` FGS'sinde ve Wi‑Fi düşük gecikme kilidiyle sürer. | **Kısmen geçti** (17 Ekim 00:43): ekran güç düğmesiyle 2,7 sn kapalıyken yayın kesilmedi (30 fps, kayıp yok), Buğra "hepsi sorunsuz" dedi. Ekranın uzun süre kapalı kaldığı ve telefonun kilitlendiği durum ayrıca denenecek. |
| Kamera yönü ~45°'de | Telefon eğik tutulunca dönüş 180° ile 270° arasında gidip geliyordu, PC'de görüntü dikey ile yatay arasında atlıyordu. Yön artık ancak 60°'lik belirgin bir dönüşte değişiyor. | Düzeltildi, telefona yüklendi; cihazda yeniden denenmedi. |
| Renkler iPhone uygulamasıyla aynı | Zemin, kart, metin ve ayırıcı renkleri iOS renk kataloğundan (`Canvas`, `Card`, `TextPrimary`, `TextSecondary`, `TextTertiary`, `Hairline`): koyuda zemin #000000, kartlar #1C1C22; açıkta zemin #F2F3F8, kartlar beyaz. (Zemin 29 Aralık’ta renk geçişi oldu, bkz. §23.) Marka renkleri (Çiçek, Yaprak, Alacakaranlık) aynı kaldı. `design/android/android.html` renk rolleri tablosu da güncellendi. | Bütün ekran görüntüleri iki temada ve iki dilde yeniden alındı. Telefona yüklenmedi: PC'de dayanıklılık testi sürüyor. |
| Aktarım ayrıntısı | Aktarımlar sekmesindeki ve Ana ekrandaki "Son aktarılanlar"daki her satır (süren aktarımlar dahil) ayrıntı ekranını açar: durum, yön, dosya sayısı, boyut, zaman, konum. Telefonda duran alınmış dosya için Aç ve Paylaş; tamamlanmayan gönderim için "Seç ve yeniden gönder" (Fenpo gönderdiklerinin kopyasını tutmaz). Dokununca bir şey yapmayan satır kalmadı; tıklanabilir satırlarda ok var. | Ekran görüntüleri iki temada ve iki dilde testli. **Geçti** (17 Ekim, Buğra: ayrıntı ekranı, Aç ve Paylaş çalışıyor). "Seç ve yeniden gönder" ayrıca denenmedi. |
| PC arka plandaki telefona gönderemiyordu | Sebep arka plan değil, PC yeniden başladıktan sonra bağlantının geç kurulmasıydı: Wi‑Fi 5 dakikada bir deneniyordu, PC yeniden görününce hemen denenmiyordu, BLE ise Android'in eski GATT tablosu yüzünden "enable notifications failed" döngüsüne giriyordu. Artık Wi‑Fi en geç 30 sn'de bir ve PC görününce hemen deneniyor; başarısız CCCD yazımı GATT önbelleğini temizliyor; `WifiWanted` (`2946673`) gelince telefon PC'nin kaybettiği Wi‑Fi bağlantısını bırakıp hemen yeniden bağlanıyor. | **Geçti** (17 Ekim 13:42–13:45, `b59d5fe`): ekran kapalı, Fenpo arka plandayken PC'den üç dosya ve bir pano resmi geldi. PC üç kez yeniden başladı; telefon Wi‑Fi'ye 15–36 sn'de, BLE'ye 4 sn'de döndü. `WifiWanted` bu testte hiç gerekmedi. |
| Pano, Fenpo açılınca gönderme | Android yalnızca öndeki uygulamanın panoyu okumasına izin verdiği için telefondan PC'ye tam otomatik pano olmaz. Fenpo öne gelince, son 10 dakikada kopyalanmış ve son gönderilen ya da alınandan yeni bir kopya PC'ye gider; hassas işaretli kopyalar gitmez. Diğer kısa yollar: Hızlı Ayarlar kutucuğu, bildirimdeki "Panoyu gönder", Paylaş → PC'ye gönder. PC'den telefona otomatik. | **Geçti** (18 Ekim 15:13): telefondan PC'ye 15:13:12'de gitti, PC panosuna yazdı; PC'den gelen iki metin 15:13:37 ve 15:13:51'de telefonun panosuna geldi. İlk denemelerde PC'nin "kullanılan telefonu" iPhone'du; PC panoyu yalnızca kullanılan telefona gönderiyor. |
| A5 (OTP sansürü) | | Bu telefonda denenemez: sansür Android 15 ile geldi, S10+ Android 12. Android 15+ bir telefon gerekir. |

**Cihazda denenebilenler (PC'siz):** paylaşım hedefleri ve Hızlı Ayarlar kutucukları sisteme kayıtlı (`query-activities`, `query-services`). Wi‑Fi yolu 17 dakika kesintisiz kaldı, pil değiştikçe `DeviceState` gitti.

## 23. Aralık 2026 özellikleri (uygulandı, cihazda denenmedi)

Yeni kütüphane yok. Yeni izinler:

| İzin | Ne için | Ne zaman istenir |
|---|---|---|
| `FOREGROUND_SERVICE_MEDIA_PLAYBACK`, `WAKE_LOCK` | PC'nin sesini ekran kapalıyken de çalmak | Sorulmaz |
| `WRITE_SETTINGS` | Parlaklığı PC'den ayarlamak | Ayarlar > PC'den parlaklık ve ses, isteğe bağlı |
| `ACCESS_NOTIFICATION_POLICY` | Telefonu PC'den sessize almak | Aynı sayfa, isteğe bağlı |
| `RECORD_AUDIO` (vardı), `FOREGROUND_SERVICE_MICROPHONE` | Telefonu PC’nin mikrofonu yapmak | Mikrofon ilk açılınca, Fenpo ne için olduğunu söyledikten sonra |
| `VIBRATE` (vardı) | Oyunun titreşimi | Sorulmaz |

Kararlar:

| Özellik | Karar |
|---|---|
| Eşleştirme | PC'nin `NO_ANSWER` ve `OTHER_KEY` cevaplarının kendi metinleri var, `highest_failure` 6. PC'deki düğme metinde Windows'taki adıyla geçer: "Eşleştir". Eşleştirme artık Wi‑Fi ağının kendisini kullanır, varsayılan ağ hücresel olsa da çalışır. |
| Fotoğraf yedekleme | Varsayılan kapalı. Sadece açıldıktan sonra eklenenler, `DCIM/` ve `Pictures/` altından, sadece Wi‑Fi'de, video ayrı seçenek. WorkManager değil bağlantı servisi: PC zaten ancak bağlıyken alabiliyor. Son `GENERATION_MODIFIED`, bitenler ve başarısız olanlar saklanır. Fotoğraf konumu çıkarılmış gider, çünkü `ACCESS_MEDIA_LOCATION` istenmiyor; ayar ekranı bunu söyler. |
| Yedeklenemeyen fotoğraf | Hata hemen sayılmaz (`BackupRound`): sıradakine geçilir, arada başarı olmadan art arda 3 hatada tur biter ve hiçbiri sayılmaz. Sonraki bir fotoğraf kaydedilirse ondan önce başarısız olanlara birer deneme yazılır; 5 denemede fotoğraf atlanır. "PC'de zaten var" başarı sayılmaz, çünkü PC'nin yazabildiğini göstermez. Yeni tur: yeni bağlantı, kitaplıkta değişiklik ya da bir saat. Turda önce eskiler denenir ama en çok ikisi, yeni fotoğrafa hep sıra gelir. |
| PC'yi uyandırma | `PcStatus.wake_targets` eşleşmeyle saklanır, sihirli paket yerel yayın adresine gider; düğme yalnız PC bunu bildirdiyse ve telefon ağdaysa görünür. |
| Widget | Tek `AppWidgetProvider`, `RemoteViews` ile üç boy. Glance eklenmedi: ek kütüphane ve bu kadar düğme için kazancı yok. "Dosya al" PC'den gelen son dosyayı açar. Renkler `Color.kt`'deki rollerin kopyası (`widget_colors.xml`), biri değişince diğeri de değişmeli. |
| Bağlantı uyarısı | Varsayılan kapalı; 1, 5, 15, 30 dakika. PC kapatılınca da gelir, protokolde "kapanıyorum" yok. Alarm `setAndAllowWhileIdle` ile kurulur, izin istemez; Android birkaç dakika kaydırabilir. |
| Sorun raporu | Log'dan ya da saklanan veriden kopyalanmaz, sadece adı belli durum, sürüm ve sayılardan yazılır; bu yüzden ad, adres, metin içeremez (testli). Kullanıcı önce okur, sonra paylaşır. İngilizce. |
| Hangi taraf eski | PC komutları, fotoğraf yedekleme ya da notlar yoksa PC eski; `Hello`'da bu sürümün bilmediği bir alan ya da yetenek varsa telefon eski. |
| Havada fare | Jiroskop; parmak yüzeyde basılıyken oynar, bırakınca durur. |
| Klasörler PC'de | Storage Access Framework (`OpenDocumentTree`), kalıcı izinle; `MANAGE_EXTERNAL_STORAGE` istenmez. PC'ye giden yol, seçilen klasörün kısa özeti ile Android'in belge kimliğidir; her istekte klasörün hâlâ seçili ve izinli olduğuna bakılır, gerisini Android'in kendisi engeller. Değişiklik izni ayrı, başta kapalı. Seçilen klasörün kendisi PC'den silinemez, adı değişmez. PC'nin kendi paylaşılan klasörü seçilemez. Liste 900 KB'de kesilir. Yüklenen dosya bitene kadar `.fenpo-part` ile durur ve listede görünmez; bir günden eski kalıntılar silinir. Okunamayan ya da hâlâ yüklenen klasör boş sayılmaz, hata döner. Gizli dosyalar ve Google Dokümanlar gibi dosyası olmayanlar gitmez, sayıları `left_out` ile bildirilir. |
| İptal bildirimi | PC uzaktayken yapılan iptal saklanır (yalnız bellekte), PC yeniden bağlanınca gönderilir. |
| Konuşarak yazma | Telefonun `ACTION_RECOGNIZE_SPEECH` ekranı; Fenpo sesi duymaz, mikrofon izni istemez. |
| PC'den arama | `DialNumber` yüksek öncelikli bildirim olur, dokununca `ACTION_DIAL`. Fenpo kendisi aramaz, `CALL_PHONE` istemez. Yalnız rakam, `+`, `*`, `#`, en çok 32 karakter. PC ad gönderse de çevrilecek numara bildirimde yazar. Yetenek yalnız telefon özelliği ve çevirici varsa sunulur. |
| Kamera ışığı | Camera2'de `FLASH_MODE_TORCH`; hep kapalı başlar. Işığı olmayan merceğe geçince söner ve PC'ye söylenir. Yakınlaştırma PC'ye en çok 8 bildirilir. |
| Yenilikler | `NEWS_EDITION` artınca bir kez ana ekranda. Yeni kurulumda çıkmaz. |
| PC için fotoğraf ve belge | Fotoğrafı telefonun kendi kamera uygulaması çeker (`ACTION_IMAGE_CAPTURE`), dosyayı yalnız Fenpo'nun klasörüne yazabilir. Kâğıdın köşeleri, düzleştirme, beyazlatma ve PDF Fenpo'nun kendi kodudur: ML Kit tarayıcısı Google hizmetleri ve yeni kütüphane isterdi. Köşe bulunamazsa kullanıcı sürükler. Çekilenler gönderilince, vazgeçilince ya da yeni istekte silinir. Bildirim izni yoksa ve Fenpo önde değilse PC'ye `FAILED` gider. |
| Ana ekran düzeni | Ayarlar › Ana ekran. Kısayollar, bildirim satırı ve son aktarılanlar sıralanır ve gizlenir, dört kısayol da ayrı ayrı. PC kartı ve hatırlatmalar hep üstte. Yalnız görünüşü değiştirir, özelliği kapatmaz. Tek kalan kısayol satırı doldurur. Sonraki sürümde eklenen kart, kullanıcının sırasını bozmadan komşusunun yanına gelir. |
| Görünüm ve hareket | Tasarım dosyasından ayrıldı (Sena’nın isteği; Windows’ta karar 70): bütün ekranların arkasında renk geçişi, satırlarda renkli simge kutucukları, Ayarlar ve alt ekranlar kart kart, altta yüzen gezinme çubuğu. Koyuda zemin artık düz siyah değil. Bir konu her ekranda aynı renktedir (`IconTone.of`). Hareketler `Motion.kt`’de: sekme ilk açılınca kartlar sırayla gelir, basılan kart küçülür, taşınan satır kayar; hepsi telefonun animasyon ayarına uyar. Yeni kütüphane yok, bu yüzden çubuğun arkası bulanık değil. |
| VPN üzerinden bağlantı | Kullanıcının kendi VPN’i (Tailscale, WireGuard, ZeroTier); Fenpo’nun sunucusu yok. Evin ağı hep önce gelir, VPN yalnız başka yol kalmayınca denenir (`NetworkChoice` dereceleri). VPN’deyken yeni bir Wi‑Fi gelirse bağlantı hemen kesilmez: PC o ağda gerçekten cevap verirse taşınır. Yalnız VPN’in yönlendirdiği adresler (varsayılan rota sayılmaz), telefonun kendi VPN /24’ü ya da ikisi de 100.64.0.0/10’daysa o aralık denenir; böylece internet için kullanılan bir VPN’de yabancı bir cihaza gidilmez. VPN’de DNS‑SD yok. Fotoğraf yedekleme, VPN ölçülü bir ağın üstündeyken bekler; gerisi veri paketini kullanır. Ayarlar › Bağlanma yolları’ndan kapatılır. |
| USB kablosu ve hotspot | Telefon internetini paylaşınca Android bu ağı uygulamalara `Network` olarak bildirmez. Bu yüzden telefonun kendi arayüzlerine bakılır (`OwnNetworks`): açık, hücresel ve VPN olmayan, Android’in bildirdiği ağlardan biri olmayanlar. Yalnız o alt ağdaki adresler denenir, soket bir ağa bağlanmaz. Paylaşımın başladığını `TETHER_STATE_CHANGED` duyurur (belgelenmemiş), gelmezse 10 saniyede bir bakılır. Kart USB ya da Hotspot der. |
| Yeniden `Hello` | Telefonun sunduğu bir şey değişince (izin, anahtar, erişilebilirlik) yeni sürüm PC’ye aynı oturumda yeni `Hello` gider; eski PC bunu duymadığı için onda bağlantı yenilenir. Ayırt eden: `CAPABILITY_NOTES`. PC’nin yeni `Hello`’su yeteneklerini ve adını değiştirir. |
| Bir kez oynayan açılış | Sekmenin kartları uygulama açıkken yalnız bir kez sırayla gelir; ekran, verisi okunana kadar bekler, böylece yarısı gelip sonra yeniden gelmez. |
| PC’nin sesi telefonda | Bağlantıyı telefon açar, PC yazar (`MediaStreamReceiver`, PC ekranıyla ortak). `mediaPlayback` ön plan servisi, `FOREGROUND_SERVICE_MEDIA_PLAYBACK` izni kullanıcıya sorulmaz. Elde en çok 100 ms ses tutulur, sessizlikten sonra 40 ms beklenir, geride kalınca en eskisi atılır (`SoundBuffer`). Aramada, kulaklık çıkınca, bağlantı bitince ya da düğmeyle durur ve kendiliğinden yeniden başlamaz. Medya oturumu açılmaz: PC onu telefonda çalan şarkı sanırdı; durdurma düğmesi kilit ekranında da görünen bildirimdedir. Ses, ekran paylaşımında geri dönmesin diye yakalanamaz. PC başlattığında Android arka planda servis açtırmazsa “duymak için dokun” bildirimi çıkar. |
| Telefonun sesi PC’de | Android başka uygulamaların sesini yalnız ekran yakalama onayının altında verir. Bu yüzden istek bildirim olur, onay ekran paylaşımınınkiyle aynı yoldan alınır ve `PhoneSoundService` görüntü üretmeden sesi gönderir (48 kHz stereo). Bildirim, Android’in “ekran kaydı” sorusunu önceden açıklar. Ekran paylaşımıyla birlikte çalışmaz; iki ses yönünden sonra başlayan öncekini bitirir (`SoundTurn`). Yeni Android sürümleri telefon kilitlenince yakalamayı bitirir, ses de biter. |
| PC’nin ekranı telefonda | Kendi tam ekran sayfasında, yan. Görüntü yalnız sayfa öndeyken istenir, arkaya geçince PC’ye hemen “dur” denir. Dokunma yerine tıklar, basılı tutma sağ tıktır, basılı tutup oynatma sürükler; iki parmak birlikte giderse kaydırır, açılırsa büyütür, büyüyünce tek parmak görüntüyü gezdirir. Düğmeler 4 saniyede küçük bir tutamağa çekilir. Bozuk ya da eksik karede anahtar kare istenir (saniyede en çok iki kez). PC reddederse ne yapılacağı yazılır: kilitliyse kilidi aç, kapalıysa Windows’taki Fenpo’dan izin ver. |
| Takılı klavye ve fare PC’nin ekranında | Sayfa açıkken klavye PC’nindir; yazı alanı açmak gerekmez. Harfler bu cihazın düzeninin yazdığı metin olarak, öteki tuşlar basılıp bırakıldığı anda gider, böylece Ctrl, Shift ve Alt fare için de basılı kalır. Sağ Alt yazı için olduğundan PC’de basılı tutulmaz. Fare parmak sayılmaz: gezdirmek imleci götürür, düğmeler ve tekerlek olduğu gibi gider, Android’in imleci gizlenir çünkü PC’ninki görüntüdedir. Ses ve Geri tuşu Android’de kalır. Alt+Tab ile Windows tuşu `CAPTURE_KEYBOARD` ile Android 16 QPR2’den beri alınır. Yalnız birim testlerinde denendi, gerçek klavye ve fareyle denenmedi (C125, C126) |
| PC ekranının netliği ve kaydırma | Görüntü PC ekranının kendi boyunda istenir: 2560, daha keskin ekranlarda 3840; çözücü saniyede 60 görüntüye yetmezse 1920 (`VideoLimits`). Küçültmek yazıyı sıkıştırmadan çok daha fazla bozuyordu. Tek parmak, görüntü büyütülmemişken sayfayı kaydırır. Kaydırma parmak kadar gider: PC ekranının ölçeğini söyler (`PcMonitor.scale`), bir çentik orada 100 pikseldir; parmak savurunca devam eder (`Glide`). Başka telefonda devam etmez, orada kaydırma zaten parmaktır. PC `CAPABILITY_PC_POINTER` sunuyorsa fare kullanılırken imleci Android çizer. Cihazda denenmedi (C127–C129) |
| Uzaktan kontrol girişi | Satır PC kartının hemen altında hep durur (`PcViewModel.screen()`). PC izin vermiyorsa ama sorabiliyorsa (`CAPABILITY_PC_SCREEN_ASK`) dokununca PC’nin başındakine sorulur, yanıt 75 saniye beklenir. PC eskiyse ya da Wi‑Fi yoksa satır nedenini yazar | Cihazda denenmedi |
| PC ekranının akıcılığı | Telefon PC’den ekranının yenileme hızı kadar görüntü ister (60 ile 120 arası), bit hızını PC seçer. Görüntü UDP ile gelir (`WatchedDatagrams`, Windows’ta karar 96): telefon görüntü bağlantısını açarken bir kapı ve o bağlantıya özel anahtar sunar, eksik parçayı yeniden ister, 250 ms içinde tamamlanmayanda anahtar kare ister. UDP geçmezse ya da PC eskiyse görüntü TLS bağlantısından gelir. |
| Tablet ve geniş pencere (31 Aralık) | Cihaz türüne değil pencerenin genişliğine bakılır: 600 dp'den sonra sekmeler soldaki yüzen menüde (`FenpoRail`), 640 dp'den sonra Fenpo ve PC sekmeleri iki sütun (`FenpoColumns`), 840 dp'den sonra Ayarlar ve Aktarımlar'da liste ile açılan sayfa yan yana (`FenpoPanes`, `PanesStrategy`). Açılan sayfalar en çok 640 dp geniş; dokunmatik yüzey ve fotoğraflar bütün genişliği kullanır. Hazır Material uyarlanır düzen paketi yerine Navigation 3'ün `SceneStrategy`'si: yeni bağımlılık gerekmedi |
| PC’nin faresi ve klavyesi telefonda | Erişilebilirlik hizmetiyle çalışır ve yalnız o açıkken sunulur; açılıp kapanınca PC’ye yeniden `Hello` gider. İmleç hizmetin kendi penceresidir (`TYPE_ACCESSIBILITY_OVERLAY`), ek izin istemez. Basılı tuş tek ve uzun bir dokunuştur, imleci izler; tekerlek imlecin altında kaydırır; sağ tuş geri, orta tuş ana ekran. Kenara 24 dp kadar itince PC’ye döner, sürüklerken dönmez. Bir dakika bir şey gelmezse, ekran kapanırsa ya da Wi-Fi giderse biter. Yazı Android 13’ten beri klavye gibi imlecin yerine girer (`flagInputMethodEditor`); önceki sürümlerde alanın bütün metni değiştirilir, parola alanlarına yazılmaz. Açıklama metni iki kullanımı da anlatır. |
| Notlar | Liste telefonda, uygulamanın kendi alanında (`notes.pb`) durur; yedeğe girmez, metni günlüğe yazılmaz. Yalnız Wi-Fi’den eşitlenir: PC bağlanınca hepsi (en çok 200, 512 KB’lık mesajlara bölünür), sonra her değişiklik. Son değişiklik kazanır; aynı andaysa silinen, sonra UTF-8 baytlarına göre büyük metin. Silinen not 30 gün metinsiz saklanır. PC sekmesinde PC notları biliyorsa ya da telefonda not varsa görünür. Paylaşım menüsünde “Not olarak sakla” vardır, saklamadan önce metni gösterir. |
| Aktarımı duraklatma | İki yönde, iki cihazdan da; listede, aktarımın kendi sayfasında ve bildirimde. Veri bağlantısı kapanır, gelen kısım durur, 10 dakika ve 1 saatlik süreler işlemez; bir gün sonunda iptal sayılır. PC uzaktayken duraklatılırsa PC dönünce söylenir. Duraklatılmışken gelen teklif alınmaz, PC’ye duraklatıldığı yeniden bildirilir. Yalnız kaldığı yerden sürebilen aktarımlarda ve PC bunu biliyorsa görünür. Fenpo telefonda kapanırsa aktarım eskisi gibi biter. |
| PC’den parlaklık, zil ve alarm sesi, zil modu | Sesler ve titreşim izin istemez. Parlaklık için “sistem ayarlarını değiştirme”, sessiz için “Rahatsız Etmeyin” erişimi gerekir; ikisi de isteğe bağlıdır, Ayarlar > PC’den parlaklık ve ses sayfasında verilir ve eksik izin sayılmaz. İzin yoksa PC bunu görür. Parlaklık yüzdesi Android’in kendi çubuğundaki yerdir (HLG eğrisi), ham değer değil. Yalnız `CAPABILITY_NOTES` sunan PC’ye gönderilir: PC’nin bu iş için ayrı bir yeteneği yok |
| PC’nin durumu (işlemci, bellek, sürücüler, pil) | PC sekmesinin sonunda, yalnız sekme ekrandayken; sekmeden çıkınca ya da ekran kapanınca PC’ye “dur” denir. 8 saniye haber gelmezse kart kaybolur, eski sayı gösterilmez. GB 1024 tabanlı: Windows’un Dosya Gezgini ile aynı sayı görünsün |
| PC komutları bir pano | Liste yerine renkli düğmeler, bir telefonda yan yana üç; sıra, simge ve renk PC’den. PC renk seçmediyse komutun kimliğinden hesaplanır, böylece liste değişince renk değişmez. Bilinmeyen simge yerine “oynat” |
| Birden fazla PC | Bir telefon birden fazla PC ile eşleşir, aynı anda yalnız biri kullanılır. PLAN’daki 1. açık konunun bu yarısının bu daldaki yanıtı; **ürün sahibinin onayını bekler.** Protokol değişmedi: bırakılan PC yalnız telefonun gittiğini görür. Her PC’nin listede bir numarası var; ilk PC’nin (0) kayıtları eski adlarında durur, bu yüzden eski eşleşme taşınmaz ve kaybolamaz, sonrakiler aynı adları `_1`, `_2` ekiyle kullanır. PC değiştirmek (`ConnectionStarter.changePc`) önce görüntüyü, sesi ve aktarımları bitirir, duyulmamış iptalleri, bekleyen panoyu ve PC’nin klasörlerinden kalanları siler, sonra bağlanır; süren aktarım varsa önce sorar. Duraklatılmış aktarımlar da biter (iPhone’da kendi PC’sini bekler). Fotoğraf yedekleme her PC için ayrıdır; notlar tek listedir ve hangi PC kullanılıyorsa onunla eşitlenir. Aktarım geçmişi, bildirim kuralları, hotspot ve PC’ye açılan telefon klasörleri ortaktır: PC’ye açılan klasörü eşleşmiş her PC kullanıldığı sırada görür. Dosya seçicideki belge kimliği PC’nin numarasını taşır, başka uygulamada açık kalan bir belge öbür PC’ye yazılmaz. Tek PC ile ekranlar aynı kalır. Bir PC’ye birden fazla telefon açık konu olarak durur |
| Oyun kolu | PC sekmesinde “PC’den iste” kartında, yalnız PC `CAPABILITY_PAD` sunarken. Kendi tam ekran sayfası, yan ve hep koyu. Bütün parmakları tek yüzey izler (`PadTouches`); çubuk parmağın değdiği yerde başlar, ölü bölge %12. Çubuğa basmak iki yoldan: L3/R3 düğmesi ya da çubuğa dokunup hemen yeniden basmak. Ekrandaki tetikler ya basılıdır ya değildir, ara değer yalnız gerçek koldan gelir. Saniyede en çok 120 durum gider, en yenisi kazanır, basılı tutulan 0,9 saniyede bir yinelenir (`PadLink`). Yalnız Wi‑Fi’den: PC, Wi‑Fi gidince kolu haber vermeden kapatır. Telefona bağlı gerçek kolun düğmeleri de PC’ye gider. Titreşim, PC durdurmasa da 2 saniyede biter. Durum metni kısa: “Oyun kolu” ya da “Klavye ve fare tuşları”. |
| Telefonun mikrofonu PC’de | Buğra’nın kararıyla kaldırılan web kamerası sesinden **ayrı** bir özellik: kendi satırı, kendi izni ve kendi bildirimi var; kamerayla birlikte kendiliğinden açılmaz. `microphone` ön plan servisi; Android bunu yalnız ekrandan başlattığı için Fenpo arkadayken PC’nin isteği bildirim olur (60 saniye). Android sormadan önce Fenpo ne yaptığını yazar. Sesi kapalıyken ve görüşme sırasında mikrofon gerçekten kapanır, PC’ye sessizlik gider; böylece PC’deki uygulama kopmaz. PC’ye görüşme de “sesi kapalı” olarak bildirilir, protokolde ayrı bir hâli yok. Normalde `VOICE_COMMUNICATION`, yankı ve gürültü engelleme; “Ham ses”te telefonun en sade kaynağı. Ses odağı istenmez, yoksa PC’nin telefonda çalan sesi dururdu. PC yeteneklerinde mikrofonu saymadığı için satır, Aralık 2026 özelliklerini bilen (`CAPABILITY_NOTES`) ve Wi‑Fi’den bağlı PC’de görünür. |
| Telefon ikinci ekran | PC’nin ekranıyla aynı sayfa: üstteki seçimden ya da PC sekmesindeki kendi satırından. PC’den, telefonun o an tutulduğu biçimde bir ekran istenir (uzun kenar en çok 1920, çift sayı). Sayfa bu kipte telefonla döner; boyut yarım saniye durunca yeniden istenir. PC ölçüyü kendi listesinden seçtiği için %8’e kadar fark esnetilerek kapatılır, görüntü kenardan kenara çizilir. Klavye açılınca ekran yeniden istenmez. Açılamazsa PC’nin kendi ekranı önerilir. |
| Telefonun doluluğu | Telefonun satıldığı boyut (`StorageStatsManager`, izin istemez) ve kullanıcının doldurabileceği yer. Android bunun için haber vermez; bağlıyken dakikada bir bakılır, en az 100 MB değişince PC’ye gider. |
| Kopmayan oturum | PC ve telefon `CAPABILITY_SESSION_RESUME` sunuyorsa oturum, altındaki bağlantıdan uzun yaşar. `SessionLedger` giden ve gelen mesajları sayar, alındığı söylenmeyenleri tutar; `WifiSession` kopuşta 12 saniye bekler ve bu sürede her yol aynı anda denenir. Uygulamanın gerisi aynı `PcSession` nesnesini görür, bu yüzden bir şey yeniden başlamaz. Daha iyi ya da yeni bir ağ gelirse yeni bağlantı kurulur, `Hello` cevabı gelince eskisi bırakılır. Fare, tuş, oyun kolu ve benzeri anlık girdi saklanmaz; yalnız bırakma saklanır (tuş, düğme, lazer, “uyanık kal”). Saklama sınırını aşan ya da PC’nin unuttuğu bir şey varsa yeni bir `PcSession` açılır: eksik bir oturum yerine her şeyin yeniden eşitlenmesi yeğlendi. Arada gönderilenler sığıyorsa Bluetooth’tan gider. Görüntü ve ses bağlantıları aynı `stream_id` ile yeniden açılır (`StreamWay`); kodlayıcı ve ön plan servisi durmaz, yazan taraf ayar ve anahtar kareyle başlar. Aktarım, yeniden deneme süresini beklemeden sürer. Yeteneği olmayan PC’de her şey eskisi gibidir. |
| PC’deki sayfayı sürdürme | PC sekmesi ekrana gelince PC’ye bir kez sorulur, 5 saniyede birden sık değil; kendiliğinden yinelenmez. Yalnız http(s) adresi alınır, başkası telefonda herhangi bir uygulamayı açabilirdi. Yalnız Wi‑Fi varken. “PC’deki sayfa” hızlı ayar düğmesi aynı şeyi Fenpo’yu açmadan yapar. |
| Telefondaki sayfa PC’de | PC’den kontrol için zaten var olan erişilebilirlik hizmetiyle ve yalnız Ayarlar › PC’de sürdür açıkken (varsayılan kapalı); ikisi de açıkken `CAPABILITY_OPEN_ITEM` sunulur. PC sorunca ekrandaki tarayıcının adres çubuğu ve sayfanın başlığı okunur (`BrowserScreen`), sayfanın içine bakılmaz. Hizmete bunun için `flagReportViewIds` ve `flagRetrieveInteractiveWindows` eklendi. Adres çubuğunun görünüm adları tarayıcıya göre bilinen bir listeden gelir; adları değişirse o tarayıcıda “sayfa yok” olur. Yazılmakta olan metin, arama, kısaltılmış adres ve bu cihazdan başkasında açılmayacak adres (localhost) gitmez. Tarayıcılar gizli pencereyi ortak bir yolla bildirmez: kendi düğmelerindeki “gizli” sözüne (sekiz dilde) ve “gizli sekmeleri kapat” bildirimine bakılır; emin olunamayınca gizli sayılır. Videonun yeri medya oturumundan, başlık tutarsa. Adres saklanmaz, günlüğe yazılmaz. YouTube gibi uygulamalar adres vermediği için cevap “yok”tur. |
| 4K web kamerası | Telefon 4K’yı ancak ana mercek 3840 × 2160’ı saniyede 30 kare verebiliyor **ve** kodlayıcı bunu kabul ediyorsa söyler (`PictureSupport`, `max_picture_height`). Boyut değişince kamera eski çıkışı bırakır, kodlayıcı ve `GlFrameRotator` yeniden kurulur, medya bağlantısı ve akış numarası aynı kalır; iki kodlayıcı aynı anda açılmaz. H.264 5.1 düzeyi, 25 Mbps, taban 10. Isı durumu “severe” olunca ya da 4K başlamayınca 1080’e inilir ve nedeni PC’ye ve kamera ekranına yazılır; ısıdan sonra ancak “light”a düşünce geri dönülür, hatadan sonra o yayında bir daha denenmez (`PictureLimit`). Dik tutuşta gereken geniş mercek 4K veremiyorsa ana mercekte kalınır. Telefondaki “4K” düğmesi yalnız PC boyut seçimini biliyorsa çıkar; eski PC 1080 almaya devam eder | Denenmedi (C103–C106) |
| Fotoğraf fırlatma | Ana ekrandaki Fotoğraf gönder artık son 60 fotoğrafı büyük kartlarla gösteren ekranı açar; seçici orada bir dokunuş ötede ve izin istemez. Saniyede 0,9 ekran boyundan yavaş ya da dikeyden 65°’den fazla sapan hareket fırlatma sayılmaz (`PhotoThrows`, saf ve sınanmış). Kart, satırın kenarında kesilmesin diye elde ve uçarken her şeyin üstünde çizilir (`ThrowState`); aktarım kart ekrandan çıkmadan başlar ki PC’deki uçuş ona yetişsin. `TransferOffer.thrown` yalnız `CAPABILITY_THROW` sunan PC’ye gider, ön izleme en çok 60 000 bayt. Karttaki “Gönder” aynı işi hareketsiz yapar ve düz yukarı fırlatılmış sayılır. Yarıda kalan aktarım yeniden sunulurken `thrown` aynı kalır | Denenmedi (C107–C110) |
| Bu telefonu başka bir telefondan kullanma (karar 100) | Ayarlar › Bu telefonu paylaş, varsayılan kapalı. Açıkken `PhoneHostService` dinler (`core:host`), yeniden başlatınca aynı kapıyı kullanır, mobil ağda dinlemez. Kod yalnız sayfa ekrandayken geçerlidir ve her yeni telefon burada sorulur. Karşı telefon bu telefonu PC listesinde telefon olarak görür. Ekran izni Android’in kendi sorusudur; bir kez verilir ve kimse bakmazken bekler. Telefon yeniden başlayınca, Android 15’ten beri kilitlenince de biter; sonra yine telefonun başında verilmesi gerekir. PC’ye ekran yansıtma aynı anda olmaz. Dokunma ve yazma var olan erişilebilirlik hizmetiyle ve ayrı bir anahtarla. Kodlayıcı isteğe bağlı ayarları reddederse onlarsız kurulur | İki emülatörde uygulamadan uygulamaya denendi (Android 16, 1 Ocak): eşleşme, ekran, dokunma, kaydırma, klavye, döndürme, iki yönde pano, bakan telefondan dosya, uygulama kapanınca ve güncellenince yeniden bağlanma. Gerçek telefonda denenmedi (C120–C124) |

Erişilebilirlik açıklaması ilk açılışta kaldı: Play'in güncel kuralı doğrulanamadı.
