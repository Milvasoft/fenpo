# S10: PC ekranını kodlama

Soru: PC'nin ekranı telefona neden saniyede 20 küsur görüntüyle gidiyor, ekran kartının kodlayıcısı ne kazandırır?

`dotnet run -c Release -- 4` sol üstte hareketli küçük bir pencere açar, ekranı 1920x1080 yakalar ve kodlar. Ölçülen kod uygulamanınkidir (`windows/src/Fenpo.App/Helpers`). "Görüntüden bayta", Windows'un verdiği görüntünün gönderilmeye hazır olmasına kadar geçen süredir; ağ ve telefon içinde değildir. `SAVE_TO` ortam değişkeni bir klasör gösterirse akışlar oraya yazılır.

Buğra'nın bilgisayarı (Ryzen 7 7800X3D, GeForce RTX 4070 Ti, 360 Hz ekran), 31 Aralık 2026:

| Yol | Görüntü/sn | Görüntüden bayta, ortanca | %95'i | İşlemci (bir çekirdeğin yüzdesi) |
|---|---|---|---|---|
| Önceki hâli: işlemci, 30 istenir | 21,6 | 46 ms | 50 ms | 23–65 |
| İşlemci, düzgün zamanlama, 30 | 30,2 | 4 ms | 6 ms | 32–47 |
| İşlemci, 60 | 59 | 4 ms | 8 ms | 70–105 |
| Ekran kartı, 30 | 30,2 | 1,9 ms | 3–5 ms | 1–4 |
| Ekran kartı, 60 | 60 | 1,7 ms | 2–9 ms | 6–7 |
| Ekran kartı, 120 | 106–110 | 1,8–3 ms | 10–18 ms | 6–7 |

Ne öğrenildi:

- Gecikmenin çoğu kodlayıcıdan değil bekleme sırasından geliyordu: görüntü alınıyor, sonra sırası gelene kadar `Task.Delay` ile bekleniyordu. `Task.Delay` 15 ms'lik adımlarla uyanır. Önce sıra beklenip sonra görüntü alınınca, yüksek çözünürlüklü zamanlayıcıyla, işlemci yolu da 46 ms'den 4 ms'ye indi.
- NVIDIA'nın Media Foundation kodlayıcısı düşük gecikme kipinde her görüntüyü hemen verir. Akışta sıra değiştirme yok (`pic_order_cnt_type` 2), telefon görüntü biriktirmez.
- Windows yakalamayı 60 ile sınırlar; `MinUpdateInterval` (Windows 11 24H2) sınırı kaldırır.
- Makine başka işle doluyken (Gradle derlemesi) bir turda ekran kartı yolu saniyede 15–20 görüntüye düştü, sonraki turlarda tekrarlanmadı.

## Görüntü kalitesi (1 Ocak 2027)

Soru: aynı ekran Windows'un uzak masaüstünde neden daha net? 2560x1440 bir sayfa (açık ve koyu zeminde ClearType yazı) bir saniye boyunca her görüntüde 24 piksel kaydırıldı, sonra durdu; kodlanan akış çözülüp aslıyla karşılaştırıldı (parlaklıkta SSIM, 1 kayıpsız). Saniyede 60 görüntü.

| Ne | Bit hızı | Kayarken | Durunca |
|---|---|---|---|
| Önceki hâli: 1920x1080'e küçültülmüş, ekran kartı | 12 Mbit/s | 0,839 | 0,842 |
| Kendi boyunda, ekran kartı | 22 Mbit/s | 0,997 | 0,999 |
| 1920x1080, zayıf bağlantı | 4 Mbit/s | 0,815 | 0,828 |
| Kendi boyunda, zayıf bağlantı | 4 Mbit/s | 0,927 | 0,955 |
| Aynısı, durunca bir görüntüye dört kat bit | 4 Mbit/s | 0,927 | 0,985 |
| İşlemci, kendi boyunda, önceki ayar (VBR) | 20 Mbit/s istendi, 46 geldi | 0,824 | 0,752 |
| İşlemci, CBR ve `AVEncCommonQualityVsSpeed` 34 | 21 Mbit/s | 0,999 | 0,999 |

- Kaybın neredeyse tamamı küçültmeden geliyordu, sıkıştırmadan değil. Zayıf bağlantıda bile kendi boyu daha iyi.
- NVIDIA'nın Media Foundation kodlayıcısı VBR'de çalışırken değiştirilen bit hızına uymuyor (20'den 4 Mbit/s'ye indirilince görüntüler küçülmedi); CBR'de uyuyor. `BitrateControl` bu yüzden ekran kartında hiç işe yaramıyordu.
- High profili ve CABAC belirgin bir şey kazandırmadı.

Denenmedi: Intel ve AMD ekran kartları, dizüstünde iki kartlı düzen, Windows on ARM. Kodlayıcı açılmazsa ya da yarıda bozulursa Fenpo işlemciye döner.

Karar: `docs/DECISIONS.md` #95.
