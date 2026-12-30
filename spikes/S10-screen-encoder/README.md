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

Denenmedi: Intel ve AMD ekran kartları, dizüstünde iki kartlı düzen, Windows on ARM. Kodlayıcı açılmazsa ya da yarıda bozulursa Fenpo işlemciye döner.

Karar: `docs/DECISIONS.md` #95.
