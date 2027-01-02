# Windows cihaz testleri

Telefonla denenmesi gerekenler. Her satırda yer, adım ve beklenen sonuç var. Sonucu "Durum" sütununa tarihle yaz; denenmemiş satır "—" kalır. Bluetooth ve Wi‑Fi davranışı emülatörde doğrulanamaz.

Kayıtlar: `%LOCALAPPDATA%\Packages\Milvasoft.Fenpo_*\LocalState\logs\`. Fenpo Kamera'nın hata kaydı: `%ProgramData%\Fenpo\Camera\camera.log`.

## Bağlantı ve eşleşme

| # | Yer | Adım | Beklenen | Durum |
|---|---|---|---|---|
| W1 | Ayarlar › Cihaz › Telefon ekle | **QR koduyla bağla**, telefonda Fenpo › Kodu okut | Telefon bağlanır, Genel bakış'ta "Bağlı" | — |
| W2 | Ayarlar › Cihaz | iPhone satırında **Eşleşmeyi kaldır** › Kaldır | Fenpo iPhone'u unutur, Windows Bluetooth listesinden de kalkar; Genel bakış "Eşleşmedi" | — |
| W3 | Genel bakış, Bildirimler | iPhone'da Ayarlar › Bluetooth › PC (i) › Sistem Bildirimlerini Paylaş kapalı | Üstte "iPhone bu bilgisayarla bildirim paylaşmıyor" uyarısı; anahtar açılınca 15 sn içinde kaybolur, bildirimler gelir | — |
| W4 | Genel bakış | Telefonda Fenpo açık ve Wi‑Fi üzerinden bağlıyken telefonun Bluetooth'unu, sonra Wi‑Fi'ını kapat | En geç 45 sn içinde "Bağlı değil" | — |
| W5 | Pano | Telefonun Wi‑Fi'ını 10 sn kapatıp aç; PC'den hemen ve 1 dakika sonra birer metin gönder | İkisi de telefona ulaşır | — |
| W6 | iPhone'da Fenpo önde | Paylaşım menüsünü açıp PC'ye dosya gönder, Fenpo'ya dön; PC'den telefonu çaldır | Fenpo'nun bağlantısı kopmaz, telefon çalar | — |
| W7 | Dosyalar | Telefona ve telefondan birkaç GB'lık birer dosya gönder | Aktarım sürerken telefon bağlı görünür, kayıtta "stopped answering" çıkmaz | — |
| W8 | iPhone'da Fenpo | Ana ekrana dön, 1 dakika bekle, PC'den büyük bir dosya gönder | Kayıtta oturumun kapandığı görünür; telefon Bluetooth'la çağrılıp Wi‑Fi'a gelir, dosya gider | — |
| W9 | Telefon ekle › QR kodu, Android | Kodu okut, PC'de **Eşleştir** de; Bluetooth ve mesaj izinlerini verme | "… bağlandı" ve **Bitti** düğmesi çıkar, açık adımlar beklemede görünmez | — |
| W10 | Telefon ekle › QR kodu, iPhone | Kodu okut, **Eşleştir** de, bildirim paylaşımına izin ver | Bütün adımlar işaretlenince ekran 3 sn sonra kapanır | — |
| W11 | Telefon ekle › QR kodu | Bir kere **Reddet** de; bir kere 60 sn yanıt verme; bir kere yenilenmiş kodun, bir kere kullanılmış kodun fotoğrafını okut | Her seferinde ekranda ayrı neden yazar; yanıt verilmeyince soru penceresi kendiliğinden kapanır | — |
| W12 | Telefon ekle › QR kodu | Eşleşmiş telefonda Fenpo'yu silip yeniden kur, kodu okut (telefon aynı kimliği verirse) | Eski eşleşmeyi Ayarlar › Cihaz'dan kaldırmasını söyler; kaldırınca eşleşir | — |
| W13 | Telefon ekle, uygulamasız iPhone | Android telefon bağlıyken iPhone'u Windows'tan eşleştir, bildirimlere izin ver | Adımlar Android'e göre değil iPhone'a göre ilerler, sonunda ekran kapanır | — |
| W14 | — | Bluetooth kapalıyken Fenpo'yu başlat, 1 dakika sonra Bluetooth'u aç | 10 sn içinde kayıtta "Fenpo BLE channel advertised"; telefondaki Fenpo Bluetooth'la bağlanır | — |
| W15 | — | Telefon bağlıyken bilgisayarın Bluetooth'unu kapatıp aç, üç kere | Her seferinde telefon geri gelir; nRF Connect gibi bir tarayıcıda Fenpo servisi bir kere görünür | — |
| W16 | — | Bilgisayarı 10 dakika uyut, uyandır (hem klasik uyku S3 hem modern bekleme) | Kayıtta "The PC woke up"; 1 dakika içinde iPhone bildirimleri ve telefondaki Fenpo geri gelir, servis yine bir tane | — |
| W17 | USB Bluetooth adaptörü | Fenpo çalışırken adaptörü çıkar, tak | Kayıtta kanalın durumu "NoAdapter" ya da "Off", takınca "Running" | — |
| W18 | Ayarlar › Cihaz | iPhone satırında **Eşleşmeyi kaldır**, iPhone'da da unut, Windows'tan yeniden eşleştir | Fenpo yeniden başlatılmadan aynı iPhone kullanılır | — |
| W19 | — | iPhone'u yeniden başlat, kilidini 3 dakika açma, sonra aç | iPhone listeden çıkarılmaz (kayıtta "NotAnIphone" yok), kilit açılınca bildirimler gelir | — |
| W20 | Ayarlar › Cihaz, eşleşme sihirbazı | Eşleşmeyi yalnızca iPhone'da unut, 2 dakika bekle, **Eşleşmeyi onar** ve anlatılanı yap | "Eşleşme bozuk" görünür; onarınca bildirimler yeniden gelir | — |
| W21 | Genel bakış | iPhone'u kapsama sınırında (birkaç oda ötede) 15 dakika tut, sonra yaklaş | "Bağlantı kararsız" görünebilir, "bozuk" görünmez; yaklaşınca kendiliğinden bağlanır | — |
| W22 | Ayarlar › Cihaz | İki iPhone eşleştir; sonra adı değiştirilmiş ve tanınmayan tek iPhone ile dene | **Telefonu seç** çıkar, seçilen telefon kullanılır ve yeniden başlatınca da öyle kalır | — |
| W23 | — | 1.0.14'ten güncelle | iPhone daha önce yanlışlıkla dışlandıysa kendiliğinden geri gelir; Android telefon iPhone yerine geçmez | — |
| W24 | — | Fenpo açıkken bilgisayarı başka bir Wi‑Fi ağına geçir, telefonu da | Kayıtta DNS-SD kaydı yenilenir; telefon 1 dakika içinde yeniden kod okutmadan bağlanır; `dns-sd -B _fenpo._tcp` tek kayıt gösterir | — |
| W25 | — | Fenpo'nun portunu (`settings.json`, ControlPort) başka bir programa tuttur, Fenpo'yu başlat; sonra programı kapatıp yeniden başlat | İlkinde yakın bir portla çalışır ve telefon bağlanır, ikincisinde eski porta döner | — |
| W26 | Temiz kurulum | Paketi kur, ağ "Özel" iken telefonu eşleştir | Windows güvenlik duvarı sorusu çıkmaz, telefon bağlanır. Güncellemeden sonra kural bir tane, kaldırınca yok | — |
| W27 | — | Bilgisayar adı 15 harften uzunken Android ve iPhone eşleştir | Telefonda tam ad görünür, Bluetooth adımı PC'yi bulur; önceden kısa adla eşleşmiş telefon da bağlanmaya devam eder | — |
| W28 | — | Fenpo kapalıyken `paired-apps.json`'ı yarıda kes, başlat; sonra `ble-counters.json`'ı sil, başlat | İlkinde telefonlar kaybolmaz; ikincisinde Fenpo kapanmaz, bağlantı kontrolü yeniden eşleştirmeyi söyler, eşleşince Bluetooth kanalı çalışır | — |
| W29 | İlk açılış | Android seç, telefonla kodu okut, ekranda **Eşleştir** | Soru kodun yerinde çıkar; bağlanınca "bağlandı" ekranı ve özellik listesi | — |
| W30 | İlk açılış | iPhone › **Hiçbir şey yüklemeden** | Her ekranda tek adım; Windows'ta eşleşince kendiliğinden bildirim adımına, izin verince sonuca geçer | — |
| W31 | Kod ekranı | **Sonra yap**, sonra ana sayfada **Devam et** | Sihirbaz aynı ekranda açılır; bağlanınca hatırlatma kaybolur | — |
| W32 | Kod ekranı | Telefonda Fenpo'yu silip yeniden kur, kodu okut | "… eşleşmesini kaldır ve yeniden dene"; basınca yeni kodla eşleşir | — |
| W33 | Ayarlar › Bağlantı kontrolü | Telefonun Wi‑Fi ve Bluetooth'unu kapat | "Telefon bağlı değil", ilgili satırda son çalıştığı an | — |
| W34 | Bağlantı kontrolü, "Ortak" ağ | **İzin ver**, yönetici onayı | Satır yeşile döner, telefon Wi‑Fi'den bağlanır; kural yalnızca yerel ağa açıktır | — |
| W35 | Sonuç ekranı | **Dene: telefonu çaldır** | Telefon birkaç saniye çalar ve durur | — |
| W36 | Görev çubuğu | Telefonu uzaklaştır | Simge soluklaşır, dönünce eski hâline gelir | — |
| W37 | Bildirimler | Telefona doğrulama kodu olan bir SMS gönder | Windows bildiriminde "Kodu kopyala" düğmesi; yapıştırınca yalnızca kod gelir, Win+V listesinde ve telefonda yoktur | — |
| W38 | Ayarlar › Bildirimler ve uyarılar | Bir uygulamayı **Yalnızca Fenpo'da**, birini **İçeriği gizle** yap; sessiz saatleri şimdiye ayarla | Kurala göre bildirim çıkmaz ya da yalnızca adı görünür; hepsi Fenpo'daki listede; arama yine çıkar | — |
| W39 | Ayarlar › Bildirimler ve uyarılar | Telefonun pili %20'nin altına insin; telefonu 2 dakikadan uzun uzaklaştır (uyarı açık) | Her biri için bir uyarı; şarja takılıp yeniden düşmeden tekrarlanmaz | — |
| W40 | Ayarlar › Fenpo'yu ekran paylaşımında gizle | Aç, Teams ya da OBS ile ekranı paylaş | Fenpo pencereleri karşı tarafta görünmez, kendi ekranında görünür | — |
| W41 | Dosyalar | Telefona birkaç GB'lık dosya gönderirken telefonun Wi‑Fi'sini kapat, 1 dakika sonra aç; aynısını telefondan PC'ye yap | İki yönde de "Bağlantı koptu…" yazar, telefon dönünce kaldığı yerden sürer, dosya açılır | — |
| W42 | Dosyalar | Telefonda Fenpo kapalıyken dosya bırak, Fenpo'yu PC'de kapatıp aç, sonra telefonda aç | Dosya "Telefon bağlanınca gidecek" diye durur ve telefon bağlanınca gider | — |
| W43 | Pano | Telefon uzaktayken PC'de metin kopyala, 5 dakika içinde bağla | Metin telefona gelir; daha geç bağlanınca gelmez | — |
| W44 | Telefonda fotoğraf yedeği | Aç, yeni bir fotoğraf ve video çek | Resimler\Fenpo\yıl\ay altına çekim tarihiyle gelir; ikinci kez gelmez; PC'de kapatınca telefon bekler | — |
| W45 | Dosyalar › Son fotoğraflar | Albüm seç, yalnızca videoları göster, dosya adında ara | Liste seçime uyar; "Daha fazla göster" aynı seçimle sürer | — |
| W46 | Ayarlar › Telefondan başlatılan komutlar | Not Defteri'ni ve uykuyu ekle, telefondan başlat; bilgisayarı kilitleyip yeniden dene | Çalışır; kilitliyken yalnızca izin verilen çalışır, telefonda nedeni yazar | — |
| W47 | Uyandırma | Bilgisayarı uyut, telefondan uyandır (kablolu ağ, sonra Wi‑Fi) | Ağdan uyandırma açık olan bağdaştırıcıyla uyanır | — |
| W48 | Ayarlar › Yakınlık kilidi | Bilgisayarda Bluetooth'u kapat | Ayarın altında neden çalışmayacağı yazar, açınca yazı kalkar | — |
| W49 | Bildirimler (Android) | Telefonun bağlantısını kes, bildirimden yanıt yaz | "Yanıtın gönderilemedi" bildirimi metni saklar, **Yeniden gönder** bağlanınca çalışır | — |
| W50 | Arama kutusu | Ctrl+K'ye bas; bir kişinin adını, bir mesajdan bir sözcüğü, bir ayarın adını yaz | Liste kutunun altında açılır; kişi sohbetini, ayar kendi satırını açar; sohbeti olmayan kişide yeni mesaj penceresi numarayla gelir | — |
| W51 | Ana sayfa | Eski sürümün üzerine kur | "Fenpo'da yenilikler" kartı çıkar, **Tamam** deyince bir daha çıkmaz; ilk kurulumda hiç çıkmaz | — |
| W52 | Windows bildirimi, Android | Aynı kişiden art arda üç WhatsApp mesajı al, sonra bildirimden yanıtla | Her mesaj bildirim gösterir, öncekinin yerini alır; yanıt gider ve kendi yanıtın bildirim olarak çıkmaz | — |
| W53 | Gelen arama, Android | Telefon çalarken PC'den aç ya da reddet; bir de telefondan kapat | Düğmeler çalışır, arama kartı her durumda kapanır | — |
| W54 | Bildirimler › Geçmiş | Aç; telefondan birkaç bildirim al (biri doğrulama kodu), hepsini temizle, Fenpo'yu yeniden başlat | Kod dışındakiler Geçmiş'te durur, arama kutusu da bulur; ayarı kapatınca liste boşalır | — |
| W55 | Güncelleme | Eski sürümde mesaj gönder ve arama al, sonra bu sürümü üzerine kur | Gönderilen mesajlar ve son aramalar yerinde; uygulama klasöründe `sent-messages.json`, `calls.json`, `message-contacts.json` kalmaz | — |
| W56 | PowerShell | Telefonda Fenpo açık ve bilgisayar bildirimleri açıkken `fenpo notify "Bitti" "Render tamam"` | Fenpo penceresi açılmaz, telefonda "Bitti" bildirimi çıkar; Fenpo kapalıyken komut sessizce biter | — |
| W57 | Dosyalar | Dosya Gezgini'nde iki dosya kopyala, Dosyalar sayfasında Ctrl+V; bir de metin kopyalıyken dene | İki dosya telefona gider; metinde "Kopyalanmış dosya yok" yazar | — |
| W58 | Aramalar | Telefonda Fenpo bağlıyken bir isim yaz, listeden seç, **Telefonla ara**; bir de son aramadaki telefon düğmesine bas | Telefonda isimli bildirim çıkar, dokununca çevirici numarayla açılır; arama kendiliğinden başlamaz | — |
| W59 | Kamera | Önizlemeyi başlat, yakınlaştırmayı yavaşça sona kadar çek, ışığı aç, ön kameraya geç | Görüntü sıçramadan yakınlaşır, ışık yanar; ön kamerada ışık söner ve yakınlaştırma 1× olur | — |
| W60 | Bildirimler, Android | WhatsApp'tan fotoğraf al (Wi‑Fi bağlıyken) | Fotoğraf Windows bildiriminde ve Bildirimler sayfasında görünür; "metni gizle" açık uygulamada Windows bildirimi resmi göstermez | — |
| W61 | Tepsi paneli | Telefonda müzik çalarken ses düğmelerine bas (iPhone ve Android) | Telefonun medya sesi azalır ve artar | — |
| W62 | Dosyalar, Android | Telefonda Ayarlar › PC'de görünen klasörler'den bir klasör ekle; PC'de aç, bir alt klasöre gir, yoldan geri dön, resimli bir klasörü kaydır | Yalnız seçilen klasör görünür; içindekiler doğru, resimlerin küçük görüntüsü gelir, binlerce dosyada sayfa takılmaz | — |
| W63 | Dosyalar, Android | Bir dosyayı çift tıkla; birkaç dosyayı ve içinde klasör olan bir klasörü **PC'ye kopyala**; bir klasörü masaüstüne sürükle; büyük bir klasörün kopyasını ortada iptal et | Dosya açılır; klasör yapısı aynen gelir; iptalden sonra yarım dosya kalmaz | — |
| W64 | Dosyalar, Android | Telefonda "PC değişiklik yapabilsin" kapalıyken bak; açıp yeni klasör yap, dosya bırak, ad değiştir, sil | Kapalıyken ekleme ve silme görünmez; açıkken hepsi telefonda da olur, silmeden önce sorulur | — |
| W65 | Dosyalar | Etkin telefonu iPhone ile Android arasında değiştir | Klasör bölümü yalnız Android'de görünür | — |
| W66 | Dosyalar › Telefonla çek | **Fotoğraf çek**, telefonda bildirime dokun, çek; sonra **Kopyala** ve Paint'e yapıştır, **Aç** | Durum satırı adım adım değişir, fotoğraf Aktarımlar'da ve gelen klasöründedir, bildirim çıkar | — |
| W67 | Dosyalar › Telefonla çek | **Belge tara**, üç sayfa çek, gönder | Tek PDF gelir, üç sayfa düz ve okunaklıdır | — |
| W68 | Dosyalar › Telefonla çek | Telefonda vazgeç; PC'de vazgeç; istedikten sonra Wi‑Fi'yi kapatıp aç; kamera izni kapalıyken dene | Her durumda satır ne olduğunu söyler, telefonda kamera kapanır, eski istek yeniden açılmaz | — |
| W69 | Dosyalar › Telefonla çek | Telefon web kamerasıyken bak | Düğmeler kapalıdır, nedeni yazar | — |
| W70 | Dosyalar › Telefonla çek | Dik çekilen fotoğrafı **Kopyala**, Paint'e ve Word'e yapıştır | İkisinde de dik durur | — |
| W71 | Ayarlar › Menü ve özellikler | Sırayı değiştir, **Mesajlar**'ı kapat; telefona SMS gelsin; aç, bir SMS daha gelsin | Kapalıyken menüde, ana sayfada ve aramada yok, bildirim çıkmaz; açınca Fenpo'yu yeniden başlatmadan eski ve yeni mesajlar görünür | — |
| W72 | Ayarlar › Menü ve özellikler | **Dosyalar**, **Pano**, **Aramalar** ve **Kamera**'yı sırayla kapat; her birinde telefondan dosya gönder, kopyala, telefonu çaldır, kamerayı aç. **Dosyalar**'ı bir aktarım ve bir fotoğraf yedeklemesi sürerken, **Aramalar**'ı telefon çalarken de kapat | PC hiçbirini almaz; telefon dosyada reddedildiğini söyler; süren aktarım durur, zil ve ada kapanır; açınca hepsi yeniden çalışır, yarım kalan fotoğraf sonraki bağlantıda yedeklenir | — |
| W73 | Ayarlar › Ana sayfa kartları | Kartları sırala, birini gizle; Fenpo'yu kapatıp aç | İlk kart solda, ötekiler sağda; tek kart kalınca bütün genişliği kaplar; sıra kalıcıdır | — |
| W74 | Donma izleyicisi | Fenpo açıkken PC'yi uykuya al ve uyandır; oturumu kilitle; bir dosya seçme penceresini ve Fenpo Kamera kurulumundaki yönetici onayını 2'şer dakika açık bırak; pencereyi başlığından tutup 1 dakika bırakma | Fenpo yeniden başlamaz, kayda donma notu düşmez | — |
| W75 | Bütün sayfalar | Menüden sayfa sayfa gez, bir kartın üstüne gel, bir düğmeye bas; Ayarlar’da bir şey ara ve seç | Kartlar takılmadan sırayla gelir, düğme küçülüp döner, aranan satır kısa süre parlar | — |
| W76 | Windows › Erişilebilirlik › Görsel efektler | **Animasyon efektleri**ni kapat, W75’i yinele; sonra karşıtlık temasını aç | Hiçbir şey hareket etmez; karşıtlık temasında bütün yazı ve simgeler okunur | — |
| W77 | Menünün üstündeki telefon kartı | Telefonu bağla, Bluetooth ve Wi‑Fi’yi kapat; menüyü daralt; karta tıkla | Ad, durum ve pil doğru; dar menüde taşma yok; Genel bakış açılır | — |
| W78 | Ayarlar › Evin dışından bağlan | PC’ye ve telefona Tailscale kur; aynı Wi‑Fi’de bir kez bağlan; telefonun Wi‑Fi’sini kapat | Bir dakika içinde yeniden bağlanır, Genel bakış “VPN üzerinden” der; dosya gider; ayar kapanınca bağlantı kesilir | — |
| W79 | Eşleştirme ve Bluetooth | iPhone’u kodla eşleştir, ekranı açık bırak; telefonun Bluetooth’u kopup gelsin (30 Aralık’ta Fenpo burada kapandı) | Fenpo açık kalır; kayıtta “Work on the window’s thread failed” varsa altındaki yer düzeltilir | — |
| W80 | Bluetooth kanalı | Fenpo’yu kapatıp aç, telefonda Fenpo açık | Kayıtta “channel opened” bir kez; “out of order” yok | — |
| W81 | Genel bakış | **Bağlantıyı kes**; bir dakika bekle; **Bağlan**. Bir de tepsi panelinden | Telefon kopar ve geri bağlanmaz, bilgisayar kilitlenmez; Bağlan deyince birkaç saniyede döner | — |
| W82 | Ayarlar › Telefonla paylaşım | Bağlı değilken gelen bildirimleri tutmayı aç; telefonun Wi‑Fi ve Bluetooth’unu kapat, PC’de iki bildirim al, telefonu geri bağla | İki bildirim telefonda görünür; aç‑kapa sırasında aynı bildirim iki kez gelmez | — |
| W83 | Dosyalar › QR kodla paylaş | İki dosya ekle, Fenpo’su olmayan bir telefonla kodu okut; dosyaları indir, telefondan bir fotoğraf gönder | Sayfa telefonun dilinde değil PC’nin dilinde açılır; dosyalar iner, fotoğraf Gelen dosyalar’a gelir; pencere kapanınca sayfa açılmaz | — |
| W84 | Mesajlar › Sohbetler, Android | **Sohbetleri tut**; WhatsApp’tan bir kişiden ve bir gruptan mesaj al; kişiye buradan yanıt yaz; bildirimi telefondan sil | İki sohbet görünür, grupta kimin yazdığı bellidir; yanıt WhatsApp’a gider ve iki kez görünmez; bildirim silinince yanıt kutusu kalkar | — |
| W85 | Mesajlar › Sohbetler, iPhone | WhatsApp’tan mesaj al | Sohbet görünür, yanıt kutusu yok, nedeni yazar | — |
| W86 | Ayarlar › Kısa tur | **Başlat**, sonuna kadar **İleri** | Balon menüdeki her bölümün yanında durur, sayfa da değişir; sonunda Genel bakış açılır | — |
| W87 | Dosyalar › Telefondaki klasörler (Android, "PC değişiklik yapabilsin" açık) | Bir klasöre gir, **Eşitle**, boş bir PC klasörü seç | Dosyalar iki tarafta da görünür, kart "Eşit" der | — |
| W88 | Eşitlenen klasör | PC'de bir dosya ekle, birini değiştir, birini sil; sonra telefonda aynısını yap ve **Şimdi eşitle** | PC'deki değişiklik kısa süre sonra kendiliğinden geçer; PC'de silinen Geri Dönüşüm Kutusu'nda | — |
| W89 | Eşitlenen klasör | Aynı dosyayı iki tarafta da değiştir | İki hâli de iki tarafta durur | — |
| W90 | Eşitlenen klasörde 20+ dosya | Hepsini bir tarafta sil | Kart sorar; "Silinenleri geri getir" hepsini geri getirir | — |
| W91 | Eşitleme sürerken | Telefonun Wi‑Fi'sini kapat, sonra aç | Yarım dosya kalmaz, bağlanınca sürer | — |
| W92 | Ayarlar › Cihaz, iki Android telefon | İkinciyi eşleştir; **Bu telefonu kullan** ile ilkine dön | Kullanılan telefonun adı, pili, bildirimleri gelir; öteki eşleşik kalır | — |
| W93 | İki Android telefon | Kullanılmayandan dosya paylaş | Dosya gelir | — |
| W94 | Dosyalar › raptiye düğmesi | Kutuyu aç, sürükleyip yerini değiştir, Dosya Gezgini'nden üstüne dosya bırak, Fenpo'yu yeniden aç | Kutu her pencerenin üstünde, dosya telefona gider, kutu bırakıldığı yerde açılır; üstündeki çarpı kapatır | — |
| W95 | Aramalar › Aramalar bilgisayara gelsin (GitHub paketi, Bluetooth ile eşleşik iPhone ya da Android) | Aç, telefonu başka birinden arat, adadan yanıtla | Kart "Hazır" der; ses bilgisayarın hoparlöründen gelir, bilgisayarın mikrofonu gider; adada süre, mikrofon ve bitirme | — |
| W96 | Aramalar, arama sürerken | Mikrofonu kapat/aç, Telefona al, Bilgisayara al, Tuşlar, Bitir | Her biri hemen etki eder, tuşlar karşıda duyulur | — |
| W97 | Aramalar › numara çevir, kart "Hazır" iken | Bir numarayı ara | Telefon sormadan arar, ses bilgisayarda | — |
| W98 | Kontrol › Oyun kolu, sürücü yok | Telefonda oyun kolunu aç, bir oyunda dene | Düğmeler tuşlara basar, sağ çubuk fareyi oynatır; "Tuşları ayarla" ile değişen tuş sonraki açılışta geçerli | — |
| W99 | Kontrol › Sürücüyü kur | Onayla, Windows'un sorusuna Evet de, telefonda oyun kolunu yeniden aç | Oyun Xbox kolu görür, titreşim telefona gelir; telefonun Wi‑Fi'si kapanınca hiçbir tuş basılı kalmaz | — |
| W100 | Kontrol › Telefonu mikrofon yap, VB-Cable kurulu | Aç, telefonda izin ver, ses kaydedicide "CABLE Output" seç | Telefona konuşulan bilgisayarda duyulur; telefonda sessize alınca kart söyler | — |
| W101 | Kontrol › Telefonu ikinci ekran yap | Kur, telefonda ikinci ekranı seç, bir pencereyi sağ kenardan oraya sürükle | Telefon kendi ekranını siyah kenar olmadan gösterir; bitirince ekran gider, pencereler öteki ekrana döner | — |
| W102 | İkinci ekran açıkken | Fenpo'yu Görev Yöneticisi'nden sonlandır, yeniden aç; sonra **Kaldır** | Açılışta ekran kaldırılır; Kaldır'dan sonra Aygıt Yöneticisi'nde ve `C:\VirtualDisplayDriver`'da iz kalmaz | — |
| W103 | Kontrol › iPhone'un ekranı burada görünsün | uxplay-windows'u kur, aç, iPhone'da Denetim Merkezi › Ekran Yansıtma'dan bilgisayarı seç; sonra kapat | iPhone'un ekranı ve sesi bilgisayarda; kapatınca program da kapanır, kullanıcının kendi açtığı kapanmaz | — |
| W104 | Genel bakış | Android telefonu bağla | Telefonun modeli, Android sürümü ve dolu alanı yazar; parlaklık ve zil sürgüleri telefonu değiştirir. iPhone bağlıyken o kart görünmez | — |
| W105 | Genel bakış › Kısayollar | Her düğmeye bir kez bas; **Düzenle** ile birini kapat, birinin yerini değiştir; Fenpo'yu yeniden aç | Açılıp kapanan düğmeler durumunu gösterir, ötekiler kendi sayfasını açar; düzen kalır | — |
| W106 | Genel bakış › Telefona gönder | Klasörden birkaç dosyayı karta bırak; bir de telefon bağlı değilken dene | Dosyalar telefona gider, "Son aktarılanlar"da görünür; bağlı değilken bırakılamaz | — |
| W107 | Ayarlar › Dil | Sırayla Deutsch, Español, Français, Italiano, Português, Русский seç | Fenpo o dilde açılır; menü, bildirim, tepsi paneli ve ada da aynı dilde, taşan yazı yok | — |
| W108 | Kesintisiz geçiş | Telefon ekranı PC'deyken ve büyük bir dosya giderken telefonu başka bir Wi‑Fi'ye geçir; bir kez de modemden uzaklaşıp dön | Görüntü birkaç saniye durup sürer, dosya baştan başlamaz, "telefon ayrıldı" görünmez, mesajlar iki kez gelmez | — |
| W109 | Açık sayfaya devam | PC'de bir YouTube videosunu oynat, telefonda "bilgisayardaki sayfa"yı iste; sonra gizli pencerede dene. Android telefonda bir sayfa aç, PC'de Genel bakış › Telefondaki sayfayı aç | Video telefonda aynı dakikadan açılır; gizli pencerede yalnız "gizli" denir; telefondaki sayfa PC'de açılır | — |
| W110 | Kamera › 4K görüntü | Kamera parçasını güncelle, 4K'yı aç; OBS'de Fenpo Kamera'yı 3840×2160 seç, sonra 1920×1080 seç | 4K'da ayrıntı belirgin artar, sayfada "Şu an 4K geliyor" yazar; 1080p seçince telefon 1080p'ye döner. 4K vermeyen kamerada bunu söyler | — |
| W111 | Fotoğraf fırlatma | Telefonda bir fotoğrafı üst kenardan yavaş, hızlı, sola ve sağa savur; gelen fotoğrafa tıkla, başka bir tanesini bir klasöre sürükle, birini bırak dursun; Windows'ta animasyonları kapatıp yinele | Fotoğraf savrulduğu yöne uçar, durur, netleşir; tıklayınca açılır, sürükleyince kopyalanır, dokunulmazsa 8 saniyede gider. Odak hiç değişmez. Animasyon kapalıyken yerinde belirir | — |
| W112 | Bilgisayarlar › eşleştirme | İki bilgisayarda da Fenpo'nun bu sayfasını aç, birinden ötekini eşleştir; bir kez "Farklı" de, bir kez kabul et. Sayfayı ikincisinde kapatıp yinele | Aynı altı rakam iki ekranda da çıkar; "Farklı" deyince hiçbir şey kaydedilmez, kabul edince ikisi de "Bağlı" olur. Sayfa kapalıysa nedenini söyler | — |
| W113 | Bilgisayarlar › tek fare | Fareyi kenara it, ötekinde tıkla, sürükle, tekerleği çevir, yazı yaz (Türkçe harfler, AltGr, Ctrl+C); aynı kenardan dön; Ctrl+Alt+Esc'ye bas; ötekini kilitle, sonra ağ kablosunu çek. Farklı ölçekli ve iki ekranlı bilgisayarda yinele | Fare gecikmeden geçer ve döner, hiçbir tuş basılı kalmaz. Kilitlenince ya da bağlantı kopunca fare 2 saniye içinde kendi bilgisayarına döner. Üstte nerede olduğu yazar | — |
| W114 | Bilgisayarlar › ortak pano | Birinde yazı, bağlantı ve ekran görüntüsü kopyala, ötekinde yapıştır; parola yöneticisinden kopyala; bir tarafta ortak panoyu kapat | Kopyalanan ötekinde yapışır, parola gitmez; bir taraf kapalıyken hiçbir şey gitmez | — |
| W115 | Bilgisayarlar › Ekranını aç | İzin kapalıyken dene, aç; video oynat, yazı yaz, ekran değiştir, tam ekran yap, sesi kapat; ötekini kilitle, sonra Fenpo'yu orada kapat | İzin yokken düğme kapalıdır. Görüntü akıcı, ses eşzamanlıdır; bakılan ekranda kimin baktığı yazar. Kilitlenince pencere bunu söyler, **Tekrar bağlan** çalışır | — |
| W116 | Telefon ekle | Telefon türünü sormadan önceki ekranda **Sonra yap**, telefonu kendi uygulamasından bağla | Genel bakıştaki "Telefonunu bağlamayı bitir" kendiliğinden kalkar | — |
| W117 | Ayarlar › Bağlantı denetimi | TwinDesk açıkken Fenpo'yu başlat, 1 dakika bekle; sonra TwinDesk'i kapat | Bluetooth satırı "telefonlar bu bilgisayarı bulamıyor" der; kapattıktan sonra en geç 1 dakikada düzelir | — |
| W118 | Tepsi simgesi › **Çık** | Telefon bağlıyken çık, 15 saniye bekle, Görev Yöneticisi'ne bak, Fenpo'yu yeniden aç | Fenpo.exe kalmaz, yeniden açılınca pencere gelir | — |
| W119 | Kontrol › Uzaktan kontrol kapalı | Telefonda PC › **Uzaktan kontrol**; bir kere **Şimdi değil**, 30 saniye sonra **İzin ver**; bir kere de 60 saniye bekle, bir kere soru dururken telefonda kapat; bir kere PC kilitliyken dene | Hayır ve bekleme telefonda "izin vermiyor" der; evet deyince görüntü yeniden dokunmadan gelir ve ayar açılır; telefonda kapatınca soru kaybolur; kilitliyken soru çıkmaz | — |
| W120 | Kontrol › Uzaktan kontrol, telefonda PC'nin ekranı | Bilgisayarda bir video oynat, pencere sürükle; aynısını Intel ya da AMD ekran kartlı bir bilgisayarda yap | Kayıtta "Encoding the screen: … up to 60" ve ekran kartının adı yazar; görüntü akıcıdır. Kart olmazsa "processor" yazar ve görüntü yine gelir | — |
| W121 | Aynısı | Telefonu ağın zayıf olduğu yere götür, geri getir | Görüntü bulanıklaşır ama geriden gelmez; geri gelince netleşir | — |
| W122 | Kontrol › Uzaktan kontrol, telefonda PC'nin ekranı | Bir video oynatırken kaydı aç; aynısını Tailscale üzerinden yap; bir kere de telefonu Wi-Fi'dan hücresele geçir | Kayıtta "The screen's pictures go as datagrams" yazar, görüntü takılmaz; ağ değişince görüntü sürer | — |
| W123 | Aynısı | Bilgisayarda giden UDP'yi engelleyen bir güvenlik duvarı kuralı ekle | Görüntü yine gelir; kayıtta datagram satırı çıkmaz | — |
| W124 | Kontrol sayfasında Telefondan kontrol kapalı | Telefonda Uzaktan kontrol'e dokun, bilgisayarda **İzin ver** de | Ekran gelir ve ilk dokunuş tıklar; Kontrol sayfasında “Görsün ve kullansın” yazar | — |
| W125 | Kontrol sayfasında “Yalnız izlesin” seçili | Telefonda ekranı aç ve dokun; soruya **Şimdi değil** de, dokunmayı sürdür | Görüntü sürer, bir soru çıkar, ekran yeniden açılana kadar bir daha çıkmaz | — |
| W126 | Genel bakış, birden çok cihaz | iPhone, Android telefon ve tablet eşleşikken aç; karttan karta tıkla | Bütün cihazlar yan yana, her biri kendi durumu ve piliyle; tıklama yalnız gösterilen ayrıntıyı değiştirir, hiçbirinin bağlantısı kopmaz | — |
| W127 | Bildirimler, birden çok cihaz | İki telefona da mesaj gönder; birinin Wi‑Fi ve Bluetooth'unu kapat | İkisi de PC'ye düşer, bildirimde telefonun adı yazar; kapatılan telefon ötekinin bildirimlerini silmez; yanıt doğru telefona gider | — |
| W128 | Pano, birden çok cihaz | PC'de metin kopyala; bir telefon uzaktayken yine kopyala ve 5 dakika içinde geri getir | Metin bağlı her telefona gider, geri gelen de alır; telefondan gelen metin öteki telefona iletilmez | — |
| W129 | Ses, kamera, dosya | Gösterilen cihaz iPhone'ken Android telefondan PC sesini, mikrofonu, kumandayı aç ve dosya gönder | Hepsi seçim değiştirmeden çalışır | Kısmen, 31 Aralık (S10+): PC sesi ve mikrofon çalışıyor; mikrofon 50 paket/sn, kayıp yok. Kumanda, dosya ve kamera denenmedi |
| W130 | Ayarlar › Yanında taşıdığın telefon | Bir telefonu seç, kilidi aç; ötekini, sonra seçileni uzaklaştır | Bilgisayar yalnız seçilen telefon uzaklaşınca kilitlenir | — |
| W131 | Eşleme sonucu | Telefonu eşle; telefonda Bluetooth onayını beklet | Sonuç ekranında dönen gösterge onay gelene kadar durur; "Bitir" her zaman altta görünür | — |
| W132 | Fırlatma animasyonları | Ayarlar › Görünüm'de her animasyonu seçip **Göster**'e bas; sonra telefondan yavaş, hızlı ve çapraz fotoğraf savur; animasyon sürerken alttaki pencereye tıkla; %100 ve %150 ölçekli iki ekranda dene; Windows'ta animasyonları kapatıp yinele | Fotoğraf seçilen animasyonla gelir ve durur, şekiller 3 saniyeden önce kaybolur. Tıklama alttaki pencereye gider, odak değişmez. "Her seferinde başka" aynısını art arda oynatmaz. Animasyon kapalıyken fotoğraf yerinde belirir | — |
| W133 | Bilgisayarlar ya da Kontrol › Cihazların yeri | Telefonu, tableti ve bir bilgisayarı ekranların soluna, sağına, üstüne, altına ve dik ekranın yalnız alt yarısına sürükle; her birinde fareyi yeşil çizgiye, sonra çizginin dışındaki kenara it | Fare yalnız yeşil çizgiden, oradaki cihaza geçer ve çıktığı kenardan aynı hizada döner; boş kenarda hiçbir şey olmaz | — |
| W134 | Cihazların yeri, iki Android cihaz | Telefonu bir yana, tableti öteki yana koy; menüden birini seç, fareyi ikisine de geçir | Hangi telefon seçili olursa olsun fare o kenardaki cihaza gider | — |
| W135 | Cihazların yeri, üç bilgisayar | İkisini aynı yana art arda, birini üste koy; ortadakinin Fenpo'sunu kapat | Fare birinden ötekine geçer; ortadaki kapalıyken arkasındakine geçer, satırı “Bağlı değil” der | — |
| W136 | Cihazların yeri, eski sürümden geçiş | 1.0.15'te telefonun yanını ve bilgisayarların sırasını ayarla, yeni sürümü üstüne kur | Cihazlar eski yanlarında durur | — |
| W137 | Cihazların yeri, eski Fenpo'lu telefon | Telefonu ekranın üstüne, sonra yanına koy | Üstteyken yeşil çizgi çıkmaz ve satır güncellemeyi ya da yana koymayı söyler; yandayken fare geçer | — |
| W138 | Cihazların yeri, klavye ve ekran okuyucu | Tab ile bir cihaza gel, oklarla taşı, Delete'e bas; Windows'ta bir ekranı çıkar ve tak | Ekran okuyucu cihazın adını ve her yeni yerini söyler; ekran değişince resim ve yerler 2 saniyede uyar | — |
| W139 | Ana pencerede sol üstteki cihaz listesini aç, en alttaki "Cihaz ekle"den "Telefon veya tablet"i, sonra "Bilgisayar"ı seç | Liste kapanır; ilkinde eşleştirme, ikincisinde Bilgisayarlar sayfası açılır | |
| W140 | Ekran kartında çizilen fırlatma sahneleri | Kuyruklu yıldız, Su, Geçit, Kara delik, Şimşek ve Sabun köpüğünü sırayla seçip telefondan fotoğraf savur; açık ve koyu bir pencerenin üstünde, %100 ve %150 ölçekte, yatay ve dikey fotoğrafla dene; sahne sürerken video oynat; ekran kartı olmayan bir PC'de (veya uzak masaüstünde) yinele | Sahne takılmadan oynar, masaüstü bükülüp yerine döner, sonunda fotoğraf kartı sıçramadan aynı yerde durur. Ekran kartı yoksa fotoğraf sahnesiz gelir | — |
| W141 | Savrulmadan gönderilen dosyalar | Telefonun galerisinden Paylaş › Fenpo ile bir fotoğraf, sonra video, PDF, Word, zip, .exe ve birkaç fotoğrafı birden gönder; büyük bir videoyu gönderirken iptal et; tam ekran bir oyun veya sunum açıkken yinele; karta tıkla ve sürükle | Hepsi seçili animasyonla gelir: küçükler önizlemesiyle, büyükler ikon ve ilerlemeyle; inince önizlemeye döner. İptalde kart kaybolur. Bildirim açılmaz ama bildirim merkezinde durur. Tam ekranda kart yok. .exe açılmaz, klasöründe gösterilir | — |
| W142 | Ekrana bakılırken üstteki işaret | Tabletten ya da başka bir bilgisayardan bu ekranı aç | Yazı altı saniye durur, sonra bakış bitene kadar küçük göz simgesi kalır; bakan ikisini de görmez, tıklamalar altındakine geçer | — |
| W143 | Güncellemede tepsi simgesi | Fenpo açıkken üstüne yeni sürüm kur, iki kez | Tepside tek Fenpo simgesi kalır; kapanış yarım dakika değil birkaç saniye sürer | — |
| W144 | Ekranın netliği ve hızı | 2560x1440 ya da 4K bir ekranı tablette aç; aynı Wi‑Fi’de, sonra mobil ağda VPN’le yazı oku, sayfa kaydır, bir video oynat | Kayıttaki “Encoding the screen” ekranın kendi boyunu yazar; yazı ekrandaki kadar net. Zayıf bağlantıda kaydırırken bulanıklaşır, durunca yarım saniyede netleşir, gecikme birikmez | — |
| W145 | Parça parça kaydırma | Tabletten tarayıcıda, Explorer’da, Word’de ve eski bir programda (Regedit, mmc) yavaş ve hızlı kaydır | Her yerde akıcı kayar ve parmağın gittiği kadar gider; hiçbirinde fazla hızlı değil | — |
| W146 | İmleci telefonun çizmesi | Tablete fare tak; masaüstü, yazı alanı, bağlantı, pencere kenarı ve kendi imleci olan bir programda gezdir; sonra parmakla dokun | Tek imleç görünür ve fareyi gecikmeden izler, biçimi PC’dekiyle değişir; PC’ninki ekran dururken de görüntüden hemen çıkar. Kendi imleci olan programda PC’ninki görünür. Parmakla dokununca PC’ninki döner | — |
| W147 | Sistem hizmetini kurma ve kaldırma | Kontrol › Kilit ekranı ve yönetici onayları’ndan kur; Windows’un onayını bir kez reddet, bir kez ver; sonra kaldır. Açık ve koyu temada, Türkçe ve İngilizce bak | Reddedince bir şey kurulmaz. Kurulunca telefon listesi kapalı anahtarlarla gelir. Kaldırınca hizmet, dosyası ve izinler gider | — |
| W148 | Windows Hello ve parola pencereleri | İzinli telefondan uzak ekranda Windows Hello isteyen bir iş aç, PIN yaz ve onayla | PIN yazılır, düğmeler çalışır; kayıtta hangi tuşa basıldığı görünmez | 2 Ocak, 1.0.18.1, Lenovo tabletten: Buğra denedi, çalıştı |
| W149 | Yönetici sorusu | Uzak ekrandan bir programı yönetici olarak çalıştır; Evet’e dokun, sonra programı kullan. İzinsiz bir telefonla da dene | İzinli telefonda kararan ekrandaki soru görünür ve yanıtlanır, program kullanılır. İzinsizde görüntü eskisi gibi durur | — |
| W150 | Kilit ekranı | Uzak ekran açıkken Win+L; PIN ile aç. Sonra kilitliyken uzak ekranı yeniden aç. Bakılırken iznini kapat | Kilit ekranı görünür ve açılır, açılınca görüntü kendiliğinden sürer. İzin kapanınca birkaç saniyede “kilitli” olur | — |
| W151 | Hizmetin kapısı | GitHub Actions’taki `system-helper` işi (`tools/Test-SystemHelper.ps1`) | Paketsiz program ve değiştirilmiş dosya reddedilir; kilitliyken görüntü alınır ve harf yazılır; Fenpo’su olmayan hizmet kendini siler | 2 Ocak, GitHub sanal bilgisayarı (Windows Server 2025): hepsi geçti; parola kutusunda yazılan sekiz harf göründü; bir görüntü 1024x768’de 19–32 ms |

## Aramalar

| # | Yer | Adım | Beklenen | Durum |
|---|---|---|---|---|
| A1 | — | Başka telefondan iPhone'u ara | Ada büyüyerek açılır, yeşil halka yanıp söner, bilgisayar Windows'un arama sesini çalar | — |
| A2 | Ada | Kırmızı düğme | Zil susar, arama telefonda reddedilir | — |
| A3 | — | Aramayı telefondan aç | Zil susar, ada kapanır | — |
| A4 | Ayarlar › Özellikler | "Aramada bilgisayar da çalsın" kapalı, tekrar ara | Ada çıkar, ses yok | — |

## Kamera ve ekran

| # | Yer | Adım | Beklenen | Durum |
|---|---|---|---|---|
| K1 | Kamera | **Önizlemeyi başlat**, 2 dakika bekle | Kesintisiz, gecikme yaklaşık 0,2 sn; kayıtta "packets waiting" 0–2 | — |
| K2 | Kamera › Uygulamalarda Fenpo Kamera | **Fenpo Kamera'yı kur**, yönetici onayını ver | Metin "Uygulamanın kamera ayarında Fenpo Kamera'yı seç…" olur | — |
| K3 | Windows Kamera uygulaması veya Teams | Kamera olarak **Fenpo Kamera**'yı seç | Telefonun kamerası kendiliğinden başlar, görüntü uygulamada; Fenpo'nun Kamera sayfasında "Bir uygulama kullanıyor" | — |
| K4 | Teams | Kamerayı kapat | Birkaç saniye içinde telefonun kamerası durur | — |
| K5 | Kamera › Uygulamalarda Fenpo Kamera | **Kaldır**, onay ver | Fenpo Kamera uygulamaların listesinden kalkar | — |
| E1 | Genel bakış › Ekranı yansıt (Android) | Telefonda izin ver, YouTube'da bir video aç | Görüntü ve ses bilgisayarda | — |
| E2 | iPhone'da Fenpo › PC › Ekranı PC'de göster | Yayını başlat | Bilgisayarda yansıtma penceresi kendiliğinden açılır; sadece Durdur düğmesi var | — |

## Dosyalar ve paylaşım

| # | Yer | Adım | Beklenen | Durum |
|---|---|---|---|---|
| D1 | Dosya Gezgini | Bir dosyaya sağ tık › **Fenpo ile telefona gönder** | Fenpo Dosyalar sayfasında açılır, dosya telefona gider | — |
| D2 | Dosyalar › Son fotoğraflar | Sayfayı aç | Telefonun son fotoğrafları küçük resimleriyle görünür | — |
| D3 | Dosyalar › Son fotoğraflar | Bir fotoğrafa tıkla | Gelen dosyalar klasörüne iner ve açılır | — |
| D4 | Dosyalar › Son fotoğraflar | Bir fotoğrafı masaüstüne sürükle | Asıl dosya masaüstüne gelir | — |
| D5 | Ayarlar › Telefonla paylaşım | **Klasör ekle** ile bir klasör seç; telefonda Dosyalar (iPhone) veya dosya seçici (Android) | Klasör ve içi görünür, dosya açılır, telefondan yüklenen dosya klasöre düşer | — |
| D6 | Ayarlar › Telefonla paylaşım | "PC bildirimlerini telefona gönder" aç, Windows izni ver, Uygulamaları seç'ten bir uygulama işaretle | O uygulamanın bildirimi telefonda da görünür, PC'de kapatınca telefondan da kalkar | — |
| D7 | Başka bir telefonda LocalSend | Listeden bu bilgisayarı seç, dosya gönder | PC'de "… sana dosya göndermek istiyor" bildirimi; Kabul et deyince dosya Gelen dosyalar'a iner; Reddet deyince gönderim durur | — |

## Hotspot

| # | Yer | Adım | Beklenen | Durum |
|---|---|---|---|---|
| H1 | Genel bakış › Hotspot'a bağlan | Telefonda hotspot bilgisi yokken | "Telefonda hotspot adı ve şifresi kayıtlı değil…" uyarısı | — |
| H2 | Telefonda Fenpo › Ayarlar › Hotspot (iPhone'da Kişisel Erişim Noktası) | Ad ve şifreyi gir, hotspot'u aç, PC'de **Hotspot'a bağlan** | 1 dakika içinde bilgisayar hotspot'a bağlanır, düğme "Hotspot'a bağlı" | — |
| H3 | Tepsi paneli | Hotspot düğmesi | H2 ile aynı | — |
