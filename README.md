# NebulaSimplePhotoEditor

Penceresiz, gölgeli ve yüzen araç çubuklarına sahip hafif bir WPF (.NET 8) resim görüntüleyici / düzenleyici.

## Özellikler

- **Penceresiz görünüm**: Resim, yumuşak gölgeli yuvarlak köşeli bir çerçevede açılır. Araç çubukları resmin üzerinde yüzer; fare pencereden çıkınca gizlenir.
- **Sol araç çubuğu**: Aç, farklı kaydet, geri al / yinele, sola / sağa döndür, yatay çevir.
- **Sağ üst**: Küçült, ekranı kapla, kapat pencere butonları; altında kırp, yeniden boyutlandır, rengi geliştir ve ekrana sığdır.
- **Kırpma ve en-boy oranı**: Sürüklenebilir tutamaçlar, üçler kuralı ızgarası, piksel ölçüsü. Oranlar: Serbest, Orijinal, 1:1, 4:3, 3:2, 16:9, A4; tek tıkla dikey/yatay.
- **Yeniden boyutlandırma**: Genişlik/yükseklik (piksel), en-boy oranı kilidi, %25 ile %200 arası hazır ölçekler. Yüksek kaliteli bikübik örnekleme.
- **Rengi geliştir (belge)**: Taranmış veya fotoğrafı çekilmiş belgelerde kağıdın aydınlatmasını tahmin eder; gölgeleri ve sarımsı tonu giderir, kağıdı beyazlatır, yazıyı koyulaştırır, renkli mürekkebi korur.
- Sürükle-bırak, komut satırından dosya açma, EXIF yönlendirmesi, klasör içinde ←/→ ile gezinme.

## Kısayollar

| Tuş | İşlev |
| --- | --- |
| Çift tıklama / Ctrl+O | Resim aç |
| Ctrl+S | Farklı kaydet |
| Ctrl+Z / Ctrl+Y | Geri al / Yinele |
| Fare tekerleği, Ctrl+ +/- | Yakınlaştır / uzaklaştır |
| Ctrl+0 | Ekrana sığdır |
| F11 | Ekranı kapla |
| ← / → | Klasördeki önceki / sonraki resim |
| Enter / Esc | Kırpma veya boyutlandırmayı uygula / iptal et |
