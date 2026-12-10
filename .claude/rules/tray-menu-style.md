# Kural: Tepsi (tray) menüsü tasarım stili

Sistem tepsisi menüleri (sağ tık menüsü, tepsi açılır paneli) **bundan sonra her zaman** aşağıdaki stile göre
tasarlanır. Bu kural bağımsızdır; başka bir görev tepsi menüsüne dokunduğunda da geçerlidir.

## Teknik yaklaşım

- Düz `Forms.ContextMenuStrip` (gri Win32 görünümlü) **kullanma**. Menü, temaya bağlı özel bir WPF penceresi /
  `Popup` olarak çizilir: kenarlıksız, `AllowsTransparency="True"`, `Topmost`, görev çubuğu dışında
  (`ShowInTaskbar="False"`).
- Konum: tepsi simgesine yakın, imlecin olduğu ekranın çalışma alanı (`WorkArea`) içinde kalacak şekilde
  hizalanır; görev çubuğu alttaysa menü yukarı doğru açılır.
- Odak kaybolunca (`Deactivated`), `Esc` tuşunda veya bir öğe seçilince kapanır.
- `NotifyIcon` yalnızca simge ve tıklama olayları için kalır; sağ tık özel menüyü açar.
- Referans uygulama: `TrayMenu.xaml` / `TrayMenu.xaml.cs` (stiller: `TrayCard`, `TrayItem`, `TrayIconButton`).
  Yeni tepsi menüleri bu stilleri yeniden kullanır.

## Görsel yapı

- **Dış panel:** koyu/açık temaya uygun yarı saydam yüzey, köşe yarıçapı ~8 px, 1 px ince kenarlık,
  hafif gölge. Mümkünse arka planda Mica/Acrylic (`WindowEffects`) kullanılır.
- **Gruplar ayrı kartlar halinde:** ilgili öğeler kendi yuvarlatılmış kutusu (köşe ~6 px, ince kenarlık)
  içinde toplanır; gruplar arasında ~6–8 px boşluk bırakılır. Ayırıcı çizgi (`ToolStripSeparator`) yerine
  **grup kartları** kullanılır.
- **Menü öğesi:**
  - Yükseklik ~40–42 px, iç kenar boşluğu yatayda ~10–12 px.
  - Solda **ikon kutusu**: ~28×28 px, yuvarlatılmış (köşe ~6 px), ince kenarlıklı kare içinde
    tek renkli çizgi (outline) ikon. İkonlar Segoe Fluent Icons / Segoe MDL2 Assets glifleri veya `Path`
    geometrileriyle çizilir.
  - İkon ile metin arasında ~10–12 px boşluk; metin Segoe UI, ~13–14 px, normal ağırlık.
  - Üzerine gelince (hover) satırın tamamı yuvarlatılmış arka planla hafifçe vurgulanır.
- **Seçim listesi (ör. mod / seçenek seçimi):** ayrı bir kartta, gerekirse kaydırılabilir (ince, yuvarlatılmış
  kaydırma çubuğu). Seçili öğe dolu, yuvarlatılmış bir zeminle ve solunda küçük nokta (•) ile işaretlenir;
  seçili olmayanlarda ikon kutusu yerine boşluk bırakılır, hizalama korunur.
- **Alt eylem çubuğu:** menünün en altında, sağa yaslı, yalnızca ikondan oluşan kare butonlar
  (~32×32 px, yuvarlatılmış, ince kenarlıklı) — ör. Ayarlar ⚙, Güncelle ⭳, Çıkış ⏻. Her birinde `ToolTip` olur.

## Tema uyumu (zorunlu)

Renkler sabit kodlanmaz; `ThemeManager.Apply` ile üretilen kaynaklar kullanılır ve tema değişince menü de
güncellenir (`DynamicResource`):

| Kullanım | Kaynak anahtarı |
| --- | --- |
| Dış panel zemini | `ChromeBackground` |
| Grup kartı ve alt buton zemini | `InputBackground` |
| Kart / ikon kutusu / buton kenarlığı | `ChromeBorder` |
| Öğe metni ve ikon | `ChromeForeground` |
| İkincil metin, kısayol ipucu | `ChromeSecondary` / `ChromeMuted` |
| Hover / basılı zemin | `ChromeHover` / `ChromePressed` |
| Seçili öğe zemini (liste) | `ChromePressed` veya `AccentBrush` (düşük opaklık) |
| Vurgu (seçili nokta, aktif durum) | `AccentBrush`, üzerindeki yazı `OnAccentBrush` |

- Açık, koyu ve Sistem temalarının üçünde de okunaklı olmalı; Sistem temasında Windows vurgu rengi kullanılır.
- Yüksek DPI'da bulanıklık olmamalı (vektör ikonlar, `UseLayoutRounding="True"`).

## Davranış

- Varsayılan / en sık eylem (ör. ekran alıntısı) en üst grupta yer alır.
- Tehlikeli veya oturumu bitiren eylemler (Çıkış) listenin içinde değil, alt eylem çubuğunda ikon olarak durur.
- Klavye ile gezinme desteklenir (↑/↓, Enter, Esc).
