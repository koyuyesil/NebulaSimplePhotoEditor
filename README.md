# NebulaSimplePhotoEditor

Penceresiz, gölgeli ve yüzen araç çubuklarına sahip hafif bir WPF (.NET 8) resim görüntüleyici / düzenleyici.

## Özellikler

- **Penceresiz görünüm**: Resim, yumuşak gölgeli yuvarlak köşeli bir çerçevede açılır. Araç çubukları resmin üzerine binmez; etrafındaki şeritlerde (üst, sol, sağ, alt) durur.
- **Boş ekran**: Resim yokken şeffaf, gradyanlı "SELECT IMAGE" yazısı (Gabriola); tıklayınca dosya seçilir, dosya sürüklenip bırakılabilir.
- **Sol araç çubuğu**: Aç, farklı kaydet, geri al / yinele, sola / sağa döndür, yatay çevir.
- **Üst şerit**: Görünüm ayarları (⚙), küçült, ekranı kapla, kapat pencere butonları.
- **Tema ve çerçeve**: Açık / koyu / sistem teması. Sistem modunda Windows'un açık/koyu ayarı ve vurgu rengi kullanılır, değişince anında uyar. Çerçeve: buzlu cam (arkası bulanık, temaya / vurgu rengine göre renkli; varsayılan), şeffaf, opak ya da siyah; saydamlık ayarlanabilir. Tam ekranda çerçeve her zaman opaktır. Ayarlar `%AppData%\NebulaSimplePhotoEditor\settings.json` dosyasında saklanır.
- **Pencere resme uyar**: Yakınlaştırınca pencere büyür, uzaklaştırınca küçülür; görünen pencere en fazla ekran genişliğinin %80'i ve ekran yüksekliği kadar olur, sonrasında yakınlaştırma pencere içinde sürer.
- **Sağ araç çubuğu**: Kırp, perspektif düzelt, yeniden boyutlandır, rengi geliştir ve ekrana sığdır.
- **Perspektif düzeltme (belge)**: Eğik çekilmiş belge fotoğrafında 4 köşeyi sürükleyin (açılışta kenarlar otomatik bulunmaya çalışılır); sonuç düz taranmış gibi dikdörtgene açılır.
- **Kırpma ve en-boy oranı**: Sürüklenebilir tutamaçlar, üçler kuralı ızgarası, piksel ölçüsü. Oranlar: Serbest, Orijinal, 1:1, 4:3, 3:2, 16:9, A4; tek tıkla dikey/yatay.
- **Yeniden boyutlandırma**: Genişlik/yükseklik (piksel), en-boy oranı kilidi, %25 ile %200 arası hazır ölçekler. Yüksek kaliteli bikübik örnekleme.
- **Rengi geliştir (belge)**: Taranmış veya fotoğrafı çekilmiş belgelerde kağıdın aydınlatmasını tahmin eder; gölgeleri ve sarımsı tonu giderir, kağıdı beyazlatır, yazıyı koyulaştırır, renkli mürekkebi korur.
- **Ekran alıntısı (Windows 7 Ekran Alıntısı Aracı gibi)**: Serbest biçim, dikdörtgen, pencere ve tam ekran. Boş ekrandaki butonlar, sol çubuktaki ✂ menüsü, Ctrl+N, her yerden **Ctrl+PrtSc** ya da sistem tepsisi simgesiyle başlatılır. Alıntı otomatik olarak panoya kopyalanır ve düzenleyicide açılır.
- **İşaretleme**: Kalem, vurgulayıcı ve silgi; 6 renk, 3 kalınlık. **Shift** basılı tutarak çizilen çizgi yatay ya da dikey olarak sabitlenir. Enter ile resme işlenir (geri alınabilir).
- **Sistem tepsisi**: Kapat'a basınca uygulama tepside çalışmayı sürdürür (ayarlardan kapatılabilir). Simgeye tıklayınca ekran alıntısı alınır; sağ tık menüsünde alıntı modları, göster, aç ve çıkış bulunur.
- **Pencere davranışı**: Pencere modunda pencere her zaman resmin en-boy oranındadır; yakınlaştırma titremeden tek adımda boyutlanır. Çerçeveye / şeritlere çift tıklayınca tam ekran ↔ pencere; resme çift tıklayınca dosya açılır. F1 ile kısayol listesi.
- Sürükle-bırak, komut satırından dosya açma, EXIF yönlendirmesi, klasör içinde ←/→ ile gezinme.

## Kısayollar

| Tuş | İşlev |
| --- | --- |
| Resme çift tık / Ctrl+O | Resim aç |
| Ctrl+S | Farklı kaydet |
| Ctrl+C / Ctrl+V | Resmi panoya kopyala / panodan yapıştır |
| Ctrl+Z / Ctrl+Y | Geri al / Yinele |
| Ctrl+N | Yeni ekran alıntısı (son kullanılan mod) |
| Ctrl+PrtSc | Her yerden ekran alıntısı (uygulama tepsideyken de) |
| 1 · 2 · 3 · 4 (alıntı ekranında) | Serbest · dikdörtgen · pencere · tam ekran |
| C · P · M · B · E | Kırp · perspektif · işaretle · boyutlandır · rengi geliştir |
| K · V · S (işaretlemede) | Kalem · vurgulayıcı · silgi; 1/2/3 kalınlık |
| Shift + sürükle (işaretlemede) | Yatay / dikey düz çizgi |
| L / R · H | Sola / sağa döndür · yatay çevir |
| Fare tekerleği, + / − | İmlecin olduğu noktaya yakınlaştır / uzaklaştır |
| Sürükle (sol tuş) / orta tuş | Yakınlaştırılmış resmi kaydır |
| F · Ctrl+0 / Ctrl+1 | Ekrana sığdır / gerçek boyut |
| F11 · çerçeveye çift tık | Tam ekran ↔ pencere |
| ← / → | Klasördeki önceki / sonraki resim |
| Enter / Esc | Uygula / iptal |
| F1 | Kısayol yardımı |
