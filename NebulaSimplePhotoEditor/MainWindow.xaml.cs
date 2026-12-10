using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace NebulaSimplePhotoEditor
{
    public partial class MainWindow : Window
    {
        private const double ShadowMargin = 24;
        private const double CornerRadius = 10;
        // Pencere modunda sahnenin (resim alanı) en küçük boyutu; alt şeritteki panellerin sığması için
        private const double MinContentWidth = 440;
        private const double MinContentHeight = 300;
        // Resim yokken (SELECT IMAGE + ekran alıntısı butonları) sahne boyutu
        private const double EmptyStageWidth = 620;
        private const double EmptyStageHeight = 440;
        // Resmin etrafındaki araç şeritlerinin boyutları
        private const double SideBarWidth = 64;
        private const double TopBarHeight = 54;
        private const double BottomBarHeight = 56;
        private const int MaxHistory = 30;

        private enum EditMode { None, Crop, Resize, Perspective, Markup }

        // Görüntü durumu
        private BitmapSource? current;
        private BitmapSource? savedVersion;
        private string? currentPath;
        private string? untitledName;      // kaydedilmemiş ekran alıntısı / panodan yapıştırılan resmin adı
        private readonly List<BitmapSource> undoHistory = new();
        private readonly List<BitmapSource> redoHistory = new();

        // Klasördeki diğer resimler (sol/sağ ok ile gezinme)
        private List<string> imageFiles = new();
        private int currentIndex = -1;

        // Görünüm durumu
        private double zoom = 1;
        private bool isMaximized;
        private Rect restoreBounds;
        private bool isBusy;
        private EditMode mode = EditMode.None;

        // Kırpma durumu (resim piksel koordinatlarında)
        private Rect cropPx;
        private double? cropRatioBase;
        private bool cropRatioFlipped;
        private string? dragHandle;
        private Point dragStartView;
        private Rect dragStartRect;
        private readonly Dictionary<string, Rectangle> cropHandles = new();

        // Perspektif düzeltme durumu (resim piksel koordinatlarında; TL, TR, BR, BL)
        private readonly Point[] quadPx = new Point[4];
        private readonly Ellipse[] quadHandles = new Ellipse[4];
        private int quadDragIndex = -1;

        // Yeniden boyutlandırma durumu
        private bool lockResizeRatio = true;
        private bool syncingResizeText;

        // Görünüm ayarları
        private readonly AppSettings settings = AppSettings.Load();
        private double frameAlpha = 1;
        private bool syncingSettingsUi;
        private DateTime settingsClosedAt;

        // Sistem tepsisi
        private TrayIcon? tray;
        private bool exitRequested;

        private bool HasImage => current != null;
        private string DisplayName => currentPath != null ? Path.GetFileName(currentPath) : untitledName ?? "";
        private bool IsDirty => current != null && !ReferenceEquals(current, savedVersion);
        private BitmapSource? Displayed => imageControl.Source as BitmapSource;

        public MainWindow()
        {
            InitializeComponent();
            syncingMarkUi = false;
            topRow.Height = new GridLength(TopBarHeight);
            bottomRow.Height = new GridLength(BottomBarHeight);
            leftColumn.Width = new GridLength(SideBarWidth);
            rightColumn.Width = new GridLength(SideBarWidth);
            CreateCropHandles();
            CreateQuadHandles();
            InitializeAppearance();
            InitializeTrayAndShortcuts();
            ShowPlaceholder();

            Loaded += (_, _) =>
            {
                string[] args = Environment.GetCommandLineArgs();
                if (args.Length > 1 && File.Exists(args[1]))
                    OpenFile(args[1]);
            };
        }

        #region Dosya işlemleri

        private void ShowPlaceholder()
        {
            imageControl.Source = null;
            current = null;
            savedVersion = null;
            if (!isMaximized)
            {
                Rect workArea = SystemParameters.WorkArea;
                SizeWindow(EmptyStageWidth, EmptyStageHeight,
                    new Point(workArea.Left + workArea.Width / 2, workArea.Top + workArea.Height / 2));
            }
            UpdateUi();
        }

        private void OpenFile(string path, bool rebuildList = true)
        {
            try
            {
                BitmapSource bitmap = ImageProcessor.Load(path);
                ExitMode();
                undoHistory.Clear();
                redoHistory.Clear();
                current = bitmap;
                savedVersion = bitmap;
                currentPath = path;
                untitledName = null;
                imageControl.Source = bitmap;
                if (rebuildList)
                    BuildFileList(path);
                FitWindowToImage(keepCenter: false);
                UpdateUi();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Resim yüklenemedi:\n{ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BuildFileList(string path)
        {
            string? folder = Path.GetDirectoryName(path);
            if (folder == null)
                return;
            imageFiles = Directory.EnumerateFiles(folder)
                .Where(ImageProcessor.IsSupported)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
            currentIndex = imageFiles.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        }

        private void ShowOpenDialog()
        {
            if (!ConfirmDiscardChanges())
                return;

            string extensions = string.Join(";", ImageProcessor.SupportedExtensions.Select(e => "*" + e));
            var dialog = new OpenFileDialog
            {
                Filter = $"Resim dosyaları ({extensions})|{extensions}|Tüm dosyalar (*.*)|*.*"
            };
            if (currentPath != null)
                dialog.InitialDirectory = Path.GetDirectoryName(currentPath);

            if (dialog.ShowDialog(this) == true)
                OpenFile(dialog.FileName);
        }

        private bool SaveAs()
        {
            if (current == null)
                return false;

            string name = currentPath != null ? Path.GetFileNameWithoutExtension(currentPath) + "_duzenlenmis" : untitledName ?? "resim";
            string ext = currentPath != null ? Path.GetExtension(currentPath).ToLowerInvariant() : ".png";
            var dialog = new SaveFileDialog
            {
                Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg;*.jpeg|BMP (*.bmp)|*.bmp|TIFF (*.tif)|*.tif;*.tiff",
                FileName = name,
                FilterIndex = ext switch
                {
                    ".jpg" or ".jpeg" or ".jfif" => 2,
                    ".bmp" => 3,
                    ".tif" or ".tiff" => 4,
                    _ => 1
                }
            };
            dialog.InitialDirectory = currentPath != null
                ? Path.GetDirectoryName(currentPath)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

            if (dialog.ShowDialog(this) != true)
                return false;

            try
            {
                ImageProcessor.Save(current, dialog.FileName);
                savedVersion = current;
                currentPath = dialog.FileName;
                untitledName = null;
                BuildFileList(dialog.FileName);
                UpdateUi();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Kaydedilemedi:\n{ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>Kaydedilmemiş değişiklik varsa kullanıcıya sorar. Devam edilebilirse true döner.</summary>
        private bool ConfirmDiscardChanges()
        {
            if (!IsDirty)
                return true;

            var result = MessageBox.Show(this,
                "Kaydedilmemiş değişiklikler var. Kaydetmek ister misiniz?",
                "Nebula", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return result switch
            {
                MessageBoxResult.Yes => SaveAs(),
                MessageBoxResult.No => true,
                _ => false
            };
        }

        private void Navigate(int direction)
        {
            if (mode != EditMode.None || imageFiles.Count < 2 || !ConfirmDiscardChanges())
                return;
            currentIndex = (currentIndex + direction + imageFiles.Count) % imageFiles.Count;
            OpenFile(imageFiles[currentIndex], rebuildList: false);
        }

        #endregion

        #region Düzenleme geçmişi

        private void ApplyEdit(BitmapSource result, bool refit)
        {
            if (current == null)
                return;
            undoHistory.Add(current);
            if (undoHistory.Count > MaxHistory)
                undoHistory.RemoveAt(0);
            redoHistory.Clear();
            ShowEdited(result, refit);
        }

        private void ShowEdited(BitmapSource bitmap, bool refit)
        {
            current = bitmap;
            imageControl.Source = bitmap;
            if (refit)
                FitWindowToImage(keepCenter: true);
            UpdateUi();
        }

        private void Undo()
        {
            if (current == null || undoHistory.Count == 0 || isBusy)
                return;
            ExitMode();
            BitmapSource previous = undoHistory[^1];
            undoHistory.RemoveAt(undoHistory.Count - 1);
            redoHistory.Add(current);
            ShowEdited(previous, SizeDiffers(previous, current));
        }

        private void Redo()
        {
            if (current == null || redoHistory.Count == 0 || isBusy)
                return;
            ExitMode();
            BitmapSource next = redoHistory[^1];
            redoHistory.RemoveAt(redoHistory.Count - 1);
            undoHistory.Add(current);
            ShowEdited(next, SizeDiffers(next, current));
        }

        private static bool SizeDiffers(BitmapSource a, BitmapSource b) =>
            a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight;

        private async Task RunBusyAsync(string message, Func<BitmapSource, BitmapSource> operation, bool refit)
        {
            if (current == null || isBusy)
                return;

            BitmapSource source = current;
            isBusy = true;
            busyText.Text = message;
            busyOverlay.Visibility = Visibility.Visible;
            layoutGrid.IsEnabled = false;
            try
            {
                BitmapSource result = await Task.Run(() => operation(source));
                ApplyEdit(result, refit);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"İşlem başarısız:\n{ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isBusy = false;
                busyOverlay.Visibility = Visibility.Collapsed;
                layoutGrid.IsEnabled = true;
                UpdateUi();
            }
        }

        #endregion

        #region Pencere boyutu, yakınlaştırma ve kaydırma

        // Pencere modunda sahne (resim alanı) her zaman resmin en-boy oranındadır ve zoom ile
        // birlikte büyür / küçülür. Sınırlar: görünen pencere en çok ekran genişliğinin %80'i ve
        // çalışma alanı yüksekliği; en az MinContent. Sınıra ulaşınca yakınlaştırma pencere içinde sürer.
        //
        // Titreme olmaması için pencere boyutu kare kare canlandırılmaz: katmanlı (şeffaf) pencerede
        // her konum/boyut değişikliği bir kare eski içerikle görünür. Bu yüzden pencereyi değiştiren
        // zoom adımları tek seferde ve tek SetWindowPos çağrısıyla uygulanır; yumuşak animasyon yalnızca
        // pencere boyutu değişmeyen (sınırdaki ya da tam ekran) yakınlaştırmada kullanılır.
        private const double MaxWindowWidthRatio = 0.8;
        private const double MaxZoomLevel = 32;            // %3200
        private const double WheelNotch = 120;
        private const double ZoomPerNotch = 1.15;          // bir tekerlek çentiği = %15
        private const double ZoomStepKeyboard = 1.25;

        private Point viewOffset;          // resmin sol üst köşesinin sahnedeki konumu
        private double targetZoom = 1;
        private Point zoomAnchor;          // masaüstü koordinatı (DIP): bu nokta yakınlaştırırken yerinde kalır
        private bool zoomAnimating;
        private bool isPanning;
        private Point panStart;
        private Point panStartOffset;

        /// <summary>Gölge kenar boşluğu (buzlu camda ve tam ekranda 0).</summary>
        private double Inset => rootGrid.Margin.Left;

        private Size StageSize
        {
            get
            {
                Rect workArea = SystemParameters.WorkArea;
                double w = isMaximized ? workArea.Width : Width - 2 * Inset;
                double h = isMaximized ? workArea.Height : Height - 2 * Inset;
                return new Size(Math.Max(1, w - 2 * SideBarWidth), Math.Max(1, h - TopBarHeight - BottomBarHeight));
            }
        }

        /// <summary>Sahnenin sol üst köşesi, masaüstü koordinatında (DIP).</summary>
        private Point StageOrigin => new(Left + Inset + SideBarWidth, Top + Inset + TopBarHeight);

        /// <summary>Pencere modunda sahnenin ulaşabileceği en büyük boyut.</summary>
        private static Size MaxStageSize
        {
            get
            {
                Rect workArea = SystemParameters.WorkArea;
                double maxVisibleW = Math.Min(workArea.Width, SystemParameters.PrimaryScreenWidth * MaxWindowWidthRatio);
                return new Size(maxVisibleW - 2 * SideBarWidth, workArea.Height - TopBarHeight - BottomBarHeight);
            }
        }

        /// <summary>Pencere modunda sahnenin resme göre ölçek aralığı (en-boy oranı korunur).</summary>
        private (double Min, double Max) WindowScaleRange(BitmapSource bmp)
        {
            Size max = MaxStageSize;
            double sMax = Math.Min(max.Width / bmp.PixelWidth, max.Height / bmp.PixelHeight);
            double sMin = Math.Min(sMax, Math.Max(MinContentWidth / bmp.PixelWidth, MinContentHeight / bmp.PixelHeight));
            return (sMin, sMax);
        }

        /// <summary>Verilen zoom için pencere modundaki sahne boyutu (resmin en-boy oranında).</summary>
        private Size WindowStageFor(double z)
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return new Size(EmptyStageWidth, EmptyStageHeight);
            var (sMin, sMax) = WindowScaleRange(bmp);
            double s = Math.Clamp(z, sMin, sMax);
            return new Size(Math.Round(bmp.PixelWidth * s), Math.Round(bmp.PixelHeight * s));
        }

        /// <summary>Resmin tamamen göründüğü zoom (pencere modunda %100'ü geçmez).</summary>
        private double FitZoom()
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return 1;
            if (isMaximized)
            {
                Size s = StageSize;
                return Math.Min(s.Width / bmp.PixelWidth, s.Height / bmp.PixelHeight);
            }
            return Math.Min(1, WindowScaleRange(bmp).Max);
        }

        private double MinZoom() => Math.Min(FitZoom(), 1) * 0.25;

        private Point WindowCenter => new(Left + Width / 2, Top + Height / 2);

        /// <summary>Resmi tamamen gösterir ve pencereyi ona göre boyutlandırır.</summary>
        private void FitWindowToImage(bool keepCenter, Point? center = null)
        {
            if (Displayed == null)
                return;
            StopZoomAnimation();
            zoom = targetZoom = FitZoom();
            if (!isMaximized)
            {
                Rect workArea = SystemParameters.WorkArea;
                Point c = center ?? (keepCenter
                    ? WindowCenter
                    : new Point(workArea.Left + workArea.Width / 2, workArea.Top + workArea.Height / 2));
                Size stageSize = WindowStageFor(zoom);
                SizeWindow(stageSize.Width, stageSize.Height, c);
            }
            viewOffset = default;
            ApplyView();
        }

        /// <summary>Pencereyi, sahne verilen boyutta ve pencere verilen merkezde olacak şekilde yerleştirir.</summary>
        private void SizeWindow(double stageWidth, double stageHeight, Point center)
        {
            double w = stageWidth + 2 * SideBarWidth + 2 * Inset;
            double h = stageHeight + TopBarHeight + BottomBarHeight + 2 * Inset;
            SetWindowBounds(center.X - w / 2, center.Y - h / 2, w, h);
        }

        /// <summary>Pencereyi, sahnenin sol üst köşesi verilen masaüstü noktasında olacak şekilde yerleştirir.</summary>
        private void PlaceStage(Point stageOrigin, Size stageSize)
        {
            double w = stageSize.Width + 2 * SideBarWidth + 2 * Inset;
            double h = stageSize.Height + TopBarHeight + BottomBarHeight + 2 * Inset;
            SetWindowBounds(stageOrigin.X - Inset - SideBarWidth, stageOrigin.Y - Inset - TopBarHeight, w, h);
        }

        /// <summary>
        /// Konum ve boyutu çalışma alanına sığdırıp tek SetWindowPos çağrısıyla uygular
        /// (ayrı ayrı Left/Top/Width/Height atamak ara durumları ekrana yansıtıp titretir).
        /// </summary>
        private void SetWindowBounds(double left, double top, double w, double h)
        {
            Rect workArea = SystemParameters.WorkArea;
            double inset = Inset;
            w = Math.Round(w);
            h = Math.Round(h);
            left = Math.Round(Math.Max(workArea.Left - inset, Math.Min(left, workArea.Right - w + inset)));
            top = Math.Round(Math.Max(workArea.Top - inset, Math.Min(top, workArea.Bottom - h + inset)));
            if (Math.Abs(Left - left) < 0.5 && Math.Abs(Top - top) < 0.5 && Math.Abs(Width - w) < 0.5 && Math.Abs(Height - h) < 0.5)
                return;

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
            {
                Matrix m = target.TransformToDevice;
                NativeMethods.SetWindowPos(hwnd, IntPtr.Zero,
                    (int)Math.Round(left * m.M11), (int)Math.Round(top * m.M22),
                    (int)Math.Round(w * m.M11), (int)Math.Round(h * m.M22),
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            }
            // WPF özelliklerini de eşitle (pencere zaten bu konumda olduğu için görsel değişiklik olmaz)
            Left = left;
            Top = top;
            Width = w;
            Height = h;
        }

        /// <summary>Geçerli zoom ve kaydırmayı resme uygular.</summary>
        private void ApplyView()
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return;

            double w = Math.Max(1, bmp.PixelWidth * zoom), h = Math.Max(1, bmp.PixelHeight * zoom);
            imageControl.Width = w;
            imageControl.Height = h;
            viewOffset = ClampOffset(viewOffset, w, h);
            imageTranslate.X = Math.Round(viewOffset.X);
            imageTranslate.Y = Math.Round(viewOffset.Y);

            // Büyük yakınlaştırmada pikseller bulanık değil, keskin kareler olarak görünsün
            RenderOptions.SetBitmapScalingMode(imageControl,
                zoom >= 3 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

            stage.Cursor = CanPan && mode == EditMode.None ? (isPanning ? Cursors.SizeAll : Cursors.Hand) : null;
            UpdateInfo();
        }

        /// <summary>Sahneden küçük eksende resmi ortalar, büyük eksende kenar boşluğu bırakmaz.</summary>
        private Point ClampOffset(Point offset, double imageW, double imageH)
        {
            Size s = StageSize;
            double x = imageW <= s.Width + 0.5 ? (s.Width - imageW) / 2 : Math.Clamp(offset.X, s.Width - imageW, 0);
            double y = imageH <= s.Height + 0.5 ? (s.Height - imageH) / 2 : Math.Clamp(offset.Y, s.Height - imageH, 0);
            return new Point(x, y);
        }

        private bool CanPan
        {
            get
            {
                BitmapSource? bmp = Displayed;
                if (bmp == null) return false;
                Size s = StageSize;
                return bmp.PixelWidth * zoom > s.Width + 1 || bmp.PixelHeight * zoom > s.Height + 1;
            }
        }

        /// <summary>
        /// Zoom'u değiştirir. Pencere modunda pencere (sınırlar içinde) resimle birlikte büyür/küçülür ve
        /// imlecin (<paramref name="anchor"/>, masaüstü DIP) altındaki resim noktası yerinde kalacak şekilde konumlanır.
        /// </summary>
        private void SetZoomAt(double newZoom, Point anchor)
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null || newZoom <= 0)
                return;

            Point origin = StageOrigin;
            var imagePoint = new Point((anchor.X - origin.X - viewOffset.X) / zoom,
                                       (anchor.Y - origin.Y - viewOffset.Y) / zoom);
            zoom = newZoom;

            if (!isMaximized)
            {
                Size stageSize = WindowStageFor(zoom);
                Size currentStage = StageSize;
                if (Math.Abs(stageSize.Width - currentStage.Width) >= 1 || Math.Abs(stageSize.Height - currentStage.Height) >= 1)
                {
                    double imgW = bmp.PixelWidth * zoom, imgH = bmp.PixelHeight * zoom;
                    // Resim sahneye sığıyorsa ortalanır; sahne başlangıcı, imleç altındaki nokta yerinde kalacak yer
                    double ox = imgW <= stageSize.Width
                        ? anchor.X - imagePoint.X * zoom - (stageSize.Width - imgW) / 2
                        : anchor.X - stageSize.Width / 2;
                    double oy = imgH <= stageSize.Height
                        ? anchor.Y - imagePoint.Y * zoom - (stageSize.Height - imgH) / 2
                        : anchor.Y - stageSize.Height / 2;
                    PlaceStage(new Point(ox, oy), stageSize);
                }
            }

            origin = StageOrigin;
            viewOffset = new Point(anchor.X - origin.X - imagePoint.X * zoom,
                                   anchor.Y - origin.Y - imagePoint.Y * zoom);
            ApplyView();
        }

        /// <summary>Zoom'u bir çarpanla değiştirir (art arda gelen tekerlek olayları birikir).</summary>
        private void ZoomBy(double factor, Point? anchor = null)
        {
            if (Displayed == null)
                return;
            Size s = StageSize;
            Point a = anchor ?? new Point(StageOrigin.X + s.Width / 2, StageOrigin.Y + s.Height / 2);
            double baseZoom = zoomAnimating ? targetZoom : zoom;
            double target = Math.Clamp(baseZoom * factor, MinZoom(), MaxZoomLevel);

            // Sığdırma seviyesinden geçerken oraya "yapış"
            double fit = FitZoom();
            if ((baseZoom - fit) * (target - fit) < 0)
                target = fit;

            // Pencere boyutunu değiştiren adım: tek seferde uygula (kare kare pencere boyutlamak titretir)
            if (!isMaximized && WindowStageFor(zoom) != WindowStageFor(target))
            {
                StopZoomAnimation();
                targetZoom = target;
                SetZoomAt(target, a);
                return;
            }

            // Pencere boyutu sabit: içerikte yumuşak geçiş
            zoomAnchor = a;
            targetZoom = target;
            if (!zoomAnimating)
            {
                zoomAnimating = true;
                CompositionTarget.Rendering += ZoomAnimation_Rendering;
            }
        }

        private void ZoomTo(double level) => ZoomBy(level / (zoomAnimating ? targetZoom : zoom));

        private void ZoomAnimation_Rendering(object? sender, EventArgs e)
        {
            // Logaritmik uzayda yaklaş: her karede kalan farkın %35'i
            double remaining = Math.Log(targetZoom / zoom);
            if (Math.Abs(remaining) < 0.002)
            {
                SetZoomAt(targetZoom, zoomAnchor);
                StopZoomAnimation();
                return;
            }
            SetZoomAt(zoom * Math.Exp(remaining * 0.35), zoomAnchor);
        }

        private void StopZoomAnimation()
        {
            if (!zoomAnimating)
                return;
            zoomAnimating = false;
            CompositionTarget.Rendering -= ZoomAnimation_Rendering;
        }

        private void Stage_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Displayed != null)
                ApplyView();
        }

        private void Stage_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // Sol tuş: düzenleme modu yokken kaydır. Orta tuş: her modda kaydır.
            bool left = e.ChangedButton == MouseButton.Left && e.ClickCount == 1 && mode == EditMode.None;
            bool middle = e.ChangedButton == MouseButton.Middle;
            if (isBusy || !CanPan || !(left || middle))
                return;

            StopZoomAnimation();
            isPanning = true;
            panStart = e.GetPosition(stage);
            panStartOffset = viewOffset;
            stage.CaptureMouse();
            stage.Cursor = Cursors.SizeAll;
            e.Handled = true;
        }

        private void Stage_MouseMove(object sender, MouseEventArgs e)
        {
            if (!isPanning)
                return;
            Point p = e.GetPosition(stage);
            viewOffset = new Point(panStartOffset.X + p.X - panStart.X, panStartOffset.Y + p.Y - panStart.Y);
            ApplyView();
        }

        private void Stage_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!isPanning)
                return;
            isPanning = false;
            stage.ReleaseMouseCapture();
            ApplyView();
            e.Handled = true;
        }

        private void ToggleMaximize()
        {
            StopZoomAnimation();
            Rect workArea = SystemParameters.WorkArea;
            if (!isMaximized)
            {
                restoreBounds = new Rect(Left, Top, Width, Height);
                isMaximized = true;
                ApplyAppearance(resizeWindow: false);   // tam ekran: opak, gölgesiz, köşesiz
                SetWindowBounds(workArea.Left, workArea.Top, workArea.Width, workArea.Height);
                btnMaximize.Content = "";
                btnMaximize.ToolTip = "Önceki boyut (F11 · çerçeveye çift tıklayın)";
                zoom = targetZoom = FitZoom();
                viewOffset = default;
                ApplyView();
            }
            else
            {
                isMaximized = false;
                ApplyAppearance(resizeWindow: false);   // pencere: seçilen çerçeve (ör. buzlu cam)
                btnMaximize.Content = "";
                btnMaximize.ToolTip = "Ekranı kapla (F11 · çerçeveye çift tıklayın)";
                Point center = new(restoreBounds.Left + restoreBounds.Width / 2, restoreBounds.Top + restoreBounds.Height / 2);
                if (Displayed != null)
                    FitWindowToImage(keepCenter: true, center);
                else
                    SizeWindow(EmptyStageWidth, EmptyStageHeight, center);
            }
        }

        private void ContentBorder_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateContentClip();

        private void UpdateContentClip()
        {
            double radius = Inset > 0 ? CornerRadius : 0;
            contentBorder.Clip = new RectangleGeometry(new Rect(contentBorder.RenderSize), radius, radius);
        }

        #endregion

        #region Görünüm: tema ve çerçeve

        private void InitializeAppearance()
        {
            // Ayar paneli, dişli butonunun sağ kenarına hizalı açılır
            settingsPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) => new[]
            {
                new CustomPopupPlacement(new Point(targetSize.Width - popupSize.Width + 8, targetSize.Height),
                    PopupPrimaryAxis.Horizontal)
            };
            settingsPopup.Closed += (_, _) => settingsClosedAt = DateTime.UtcNow;

            SourceInitialized += (_, _) =>
            {
                // Windows açık/koyu ayarı ya da vurgu rengi değişince (Sistem modunda) temayı hemen güncelle
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
                // Buzlu cam bulanıklığı pencere tanıtıcısı oluşunca etkinleştirilebilir
                ApplyAppearance(resizeWindow: false);
            };

            ApplyAppearance(resizeWindow: false);
            SyncSettingsUi();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
            if ((msg == WM_SETTINGCHANGE || msg == WM_DWMCOLORIZATIONCOLORCHANGED) && settings.Theme == ThemeMode.System)
                Dispatcher.BeginInvoke(() => ApplyAppearance(resizeWindow: false));
            return IntPtr.Zero;
        }

        /// <summary>
        /// Temayı ve çerçeveyi uygular. Pencere modunda buzlu cam için gölge kenar boşluğu kaldırılır
        /// (bulanıklık tüm pencere dikdörtgenine uygulanır); tam ekranda çerçeve her zaman opaktır.
        /// </summary>
        private void ApplyAppearance(bool resizeWindow = true)
        {
            FrameMode effective = ThemeManager.EffectiveFrame(settings, isMaximized);
            bool glass = effective == FrameMode.Glass;

            Size stageBefore = StageSize;
            Point center = WindowCenter;
            double inset = isMaximized || glass ? 0 : ShadowMargin;
            bool insetChanged = Math.Abs(inset - Inset) > 0.1;
            rootGrid.Margin = new Thickness(inset);
            shadowBorder.CornerRadius = new CornerRadius(inset > 0 ? CornerRadius : 0);
            shadowBorder.BorderThickness = new Thickness(glass ? 1 : 0);
            UpdateContentClip();

            frameAlpha = ThemeManager.Apply(settings, isMaximized);
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                WindowEffects.SetBlurBehind(hwnd, glass);
            UpdateFrameShadow();

            // Kenar boşluğu değiştiyse sahne boyutu aynı kalsın
            if (resizeWindow && insetChanged && !isMaximized)
                SizeWindow(stageBefore.Width, stageBefore.Height, center);
        }

        /// <summary>
        /// Opak çerçevede yumuşak gölge; şeffaf çerçevede gölge saydamlıkla birlikte azalır
        /// (yoksa gölge çerçevenin içinden görünüp şeffaflığı bozar). Buzlu camda ve tam ekranda gölge yok.
        /// </summary>
        private void UpdateFrameShadow()
        {
            double opacity = 0.6 * frameAlpha * frameAlpha;
            shadowBorder.Effect = Inset <= 0 || opacity < 0.05
                ? null
                : new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = opacity, Color = Colors.Black };
        }

        private void SyncSettingsUi()
        {
            syncingSettingsUi = true;
            (settings.Theme switch { ThemeMode.Light => themeLight, ThemeMode.Dark => themeDark, _ => themeSystem })
                .IsChecked = true;
            (settings.Frame switch
            {
                FrameMode.Transparent => frameTransparent,
                FrameMode.Solid => frameSolid,
                FrameMode.Black => frameBlack,
                _ => frameGlass
            }).IsChecked = true;
            opacitySlider.Value = settings.Transparency;
            opacitySlider.IsEnabled = settings.Frame is FrameMode.Glass or FrameMode.Transparent;
            opacityValue.Text = $"%{settings.Transparency}";
            syncingSettingsUi = false;
        }

        private void SettingsChanged()
        {
            ApplyAppearance();
            SyncSettingsUi();
            settings.Save();
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            // Açıkken butona basmak paneli kapatır (StaysOpen=False zaten kapattıysa yeniden açma)
            if ((DateTime.UtcNow - settingsClosedAt).TotalMilliseconds < 250)
                return;
            settingsPopup.IsOpen = !settingsPopup.IsOpen;
        }

        private void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingSettingsUi || sender is not RadioButton { Tag: string tag } ||
                !Enum.TryParse(tag, out ThemeMode theme))
                return;
            settings.Theme = theme;
            SettingsChanged();
        }

        private void Frame_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingSettingsUi || sender is not RadioButton { Tag: string tag } ||
                !Enum.TryParse(tag, out FrameMode frame))
                return;
            settings.Frame = frame;
            SettingsChanged();
        }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (syncingSettingsUi)
                return;
            settings.Transparency = (int)Math.Round(e.NewValue / 5) * 5;
            SettingsChanged();
        }

        #endregion

        #region Arayüz

        private void UpdateUi()
        {
            bool has = HasImage;
            btnSave.IsEnabled = has;
            btnUndo.IsEnabled = undoHistory.Count > 0;
            btnRedo.IsEnabled = redoHistory.Count > 0;
            btnRotateLeft.IsEnabled = has;
            btnRotateRight.IsEnabled = has;
            btnFlip.IsEnabled = has;
            btnCrop.IsEnabled = has;
            btnResize.IsEnabled = has;
            btnPerspective.IsEnabled = has;
            btnEnhance.IsEnabled = has;
            btnMarkup.IsEnabled = has;
            btnMarkup.Tag = mode == EditMode.Markup ? "active" : null;
            markupPanel.Visibility = mode == EditMode.Markup ? Visibility.Visible : Visibility.Collapsed;
            markupCanvas.Visibility = mode == EditMode.Markup ? Visibility.Visible : Visibility.Collapsed;
            btnFit.IsEnabled = has;

            btnCrop.Tag = mode == EditMode.Crop ? "active" : null;
            btnResize.Tag = mode == EditMode.Resize ? "active" : null;
            btnPerspective.Tag = mode == EditMode.Perspective ? "active" : null;
            perspectivePanel.Visibility = mode == EditMode.Perspective ? Visibility.Visible : Visibility.Collapsed;
            perspectiveCanvas.Visibility = mode == EditMode.Perspective ? Visibility.Visible : Visibility.Collapsed;
            placeholder.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            cropPanel.Visibility = mode == EditMode.Crop ? Visibility.Visible : Visibility.Collapsed;
            resizePanel.Visibility = mode == EditMode.Resize ? Visibility.Visible : Visibility.Collapsed;
            cropCanvas.Visibility = mode == EditMode.Crop ? Visibility.Visible : Visibility.Collapsed;
            infoPill.Visibility = mode == EditMode.None ? Visibility.Visible : Visibility.Collapsed;

            string fileName = DisplayName;
            Title = has ? $"{(IsDirty ? "• " : "")}{fileName} - Nebula" : "Nebula Simple Photo Editor";
            UpdateInfo();
        }

        private void UpdateInfo()
        {
            if (current == null)
            {
                infoText.Text = "Resim yok";
                return;
            }
            string fileName = DisplayName;
            string position = imageFiles.Count > 1 && currentIndex >= 0 ? $"   ·   {currentIndex + 1}/{imageFiles.Count}" : "";
            infoText.Text = $"{(IsDirty ? "• " : "")}{fileName}   ·   {current.PixelWidth} × {current.PixelHeight}   ·   %{zoom * 100:0}{position}";
        }

        private void EnterMode(EditMode newMode)
        {
            if (current == null || isBusy)
                return;
            if (mode == newMode)
            {
                ExitMode();
                return;
            }
            ExitMode();
            mode = newMode;

            if (newMode == EditMode.Crop)
            {
                cropPx = new Rect(0, 0, current.PixelWidth, current.PixelHeight);
                cropRatioBase = null;
                cropRatioFlipped = false;
                ratioFree.IsChecked = true;
                UpdateCropVisuals();
                ShowToast("Kenarları ve köşeleri sürükleyin · Enter: kırp · Esc: iptal");
            }
            else if (newMode == EditMode.Resize)
            {
                syncingResizeText = true;
                txtWidth.Text = current.PixelWidth.ToString();
                txtHeight.Text = current.PixelHeight.ToString();
                syncingResizeText = false;
                btnLockRatio.Tag = lockResizeRatio ? "active" : null;
                txtWidth.Focus();
                txtWidth.SelectAll();
                ShowToast("Genişlik veya yükseklik yazın · Enter: uygula · Esc: iptal");
            }
            else if (newMode == EditMode.Perspective)
            {
                SetQuad(ImageProcessor.DetectDocument(current) ?? DefaultQuad());
                ShowToast("Köşeleri belgenin köşelerine sürükleyin · Enter: düzelt · Esc: iptal");
            }
            else if (newMode == EditMode.Markup)
            {
                BeginMarkup();
            }

            UpdateUi();
        }

        private void ExitMode()
        {
            if (mode == EditMode.None)
                return;
            mode = EditMode.None;
            dragHandle = null;
            quadDragIndex = -1;
            if (cropCanvas.IsMouseCaptured)
                cropCanvas.ReleaseMouseCapture();
            if (perspectiveCanvas.IsMouseCaptured)
                perspectiveCanvas.ReleaseMouseCapture();
            EndMarkup();
            Keyboard.ClearFocus();
            UpdateUi();
        }

        #endregion

        #region Kırpma

        private static readonly string[] HandleNames = { "NW", "N", "NE", "E", "SE", "S", "SW", "W" };

        private void CreateCropHandles()
        {
            foreach (string name in HandleNames)
            {
                var handle = new Rectangle
                {
                    Width = 12,
                    Height = 12,
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = Brushes.White,
                    Stroke = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                    StrokeThickness = 1,
                    Tag = name,
                    Cursor = name switch
                    {
                        "NW" or "SE" => Cursors.SizeNWSE,
                        "NE" or "SW" => Cursors.SizeNESW,
                        "N" or "S" => Cursors.SizeNS,
                        _ => Cursors.SizeWE
                    }
                };
                cropHandles[name] = handle;
                cropCanvas.Children.Add(handle);
            }
        }

        /// <summary>Ekrandaki 1 birimin kaç resim pikseline karşılık geldiği (tersi).</summary>
        private double ViewScale => current == null || imageControl.ActualWidth <= 0
            ? 1
            : imageControl.ActualWidth / current.PixelWidth;

        private void ImageControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateCropVisuals();
            UpdateQuadVisuals();
            UpdateInkScale();
        }

        private void UpdateCropVisuals()
        {
            if (mode != EditMode.Crop || current == null)
                return;

            double k = ViewScale;
            double viewW = imageControl.ActualWidth, viewH = imageControl.ActualHeight;
            var v = new Rect(cropPx.X * k, cropPx.Y * k, cropPx.Width * k, cropPx.Height * k);

            cropMask.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, viewW, viewH)), new RectangleGeometry(v));

            Canvas.SetLeft(cropFrame, v.X);
            Canvas.SetTop(cropFrame, v.Y);
            cropFrame.Width = v.Width;
            cropFrame.Height = v.Height;

            // Üçler kuralı ızgarası
            var grid = new GeometryGroup();
            for (int i = 1; i <= 2; i++)
            {
                double x = v.X + v.Width * i / 3, y = v.Y + v.Height * i / 3;
                grid.Children.Add(new LineGeometry(new Point(x, v.Top), new Point(x, v.Bottom)));
                grid.Children.Add(new LineGeometry(new Point(v.Left, y), new Point(v.Right, y)));
            }
            cropGrid.Data = grid;

            foreach (var (name, handle) in cropHandles)
            {
                double x = name.Contains('W') ? v.Left : name.Contains('E') ? v.Right : v.X + v.Width / 2;
                double y = name.Contains('N') ? v.Top : name.Contains('S') ? v.Bottom : v.Y + v.Height / 2;
                Canvas.SetLeft(handle, x - handle.Width / 2);
                Canvas.SetTop(handle, y - handle.Height / 2);
            }

            cropSizeText.Text = $"{Math.Round(cropPx.Width)} × {Math.Round(cropPx.Height)}";
            Canvas.SetLeft(cropSizeLabel, v.X + 4);
            Canvas.SetTop(cropSizeLabel, v.Y >= 26 ? v.Y - 24 : v.Y + 8);
        }

        private double? CurrentCropRatio =>
            cropRatioBase is double r ? (cropRatioFlipped ? 1 / r : r) : null;

        private void Ratio_Checked(object sender, RoutedEventArgs e)
        {
            if (current == null || sender is not RadioButton { Tag: string tag })
                return;

            cropRatioFlipped = false;
            cropRatioBase = tag switch
            {
                "orig" => (double)current.PixelWidth / current.PixelHeight,
                "1:1" => 1.0,
                "4:3" => 4.0 / 3.0,
                "3:2" => 3.0 / 2.0,
                "16:9" => 16.0 / 9.0,
                "A4" => 210.0 / 297.0,
                _ => null
            };

            // Dikey resimlerde yatay oranları otomatik olarak dikeye çevir
            if (cropRatioBase is double ratio && tag != "orig" && tag != "A4" && ratio > 1 &&
                current.PixelHeight > current.PixelWidth)
            {
                cropRatioFlipped = true;
            }
            FitCropToRatio();
        }

        private void Orientation_Click(object sender, RoutedEventArgs e)
        {
            if (cropRatioBase == null)
            {
                // Serbest modda seçimi 90° çevir (merkez sabit)
                if (current == null) return;
                double cx = cropPx.X + cropPx.Width / 2, cy = cropPx.Y + cropPx.Height / 2;
                double w = Math.Min(cropPx.Height, current.PixelWidth), h = Math.Min(cropPx.Width, current.PixelHeight);
                cropPx = new Rect(Math.Clamp(cx - w / 2, 0, current.PixelWidth - w), Math.Clamp(cy - h / 2, 0, current.PixelHeight - h), w, h);
                UpdateCropVisuals();
                return;
            }
            cropRatioFlipped = !cropRatioFlipped;
            FitCropToRatio();
        }

        /// <summary>Seçilen orana sahip, resme sığan en büyük ortalanmış kırpma alanını seçer.</summary>
        private void FitCropToRatio()
        {
            if (current == null)
                return;
            double W = current.PixelWidth, H = current.PixelHeight;
            if (CurrentCropRatio is double r)
            {
                double w = W, h = W / r;
                if (h > H) { h = H; w = H * r; }
                cropPx = new Rect((W - w) / 2, (H - h) / 2, w, h);
            }
            UpdateCropVisuals();
        }

        private void CropCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (current == null)
                return;
            dragHandle = (e.OriginalSource as FrameworkElement)?.Tag as string ?? "new";
            dragStartView = e.GetPosition(cropCanvas);
            dragStartRect = cropPx;
            cropCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void CropCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (dragHandle == null || current == null || !cropCanvas.IsMouseCaptured)
                return;

            double k = ViewScale;
            Point p = e.GetPosition(cropCanvas);
            double dx = (p.X - dragStartView.X) / k, dy = (p.Y - dragStartView.Y) / k;
            double W = current.PixelWidth, H = current.PixelHeight;

            Rect? result = dragHandle switch
            {
                "move" => new Rect(
                    Math.Clamp(dragStartRect.X + dx, 0, W - dragStartRect.Width),
                    Math.Clamp(dragStartRect.Y + dy, 0, H - dragStartRect.Height),
                    dragStartRect.Width, dragStartRect.Height),
                "new" => NewSelection(new Point(dragStartView.X / k, dragStartView.Y / k), dx, dy, W, H),
                _ => ResizeSelection(dragStartRect, dragHandle, dx, dy, W, H)
            };

            if (result is Rect r)
            {
                cropPx = r;
                UpdateCropVisuals();
            }
        }

        private void CropCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            dragHandle = null;
            cropCanvas.ReleaseMouseCapture();
            e.Handled = true;
        }

        private Rect? NewSelection(Point anchor, double dx, double dy, double W, double H)
        {
            double ax = Math.Clamp(anchor.X, 0, W), ay = Math.Clamp(anchor.Y, 0, H);
            double bx = Math.Clamp(ax + dx, 0, W), by = Math.Clamp(ay + dy, 0, H);
            double w = Math.Abs(bx - ax), h = Math.Abs(by - ay);

            if (CurrentCropRatio is double r && w > 0 && h > 0)
            {
                // Sürüklenen kutunun içine sığan oranlı dikdörtgen
                if (w / h > r) w = h * r; else h = w / r;
            }
            if (w < 4 || h < 4)
                return null;

            double x = bx >= ax ? ax : ax - w;
            double y = by >= ay ? ay : ay - h;
            return new Rect(x, y, w, h);
        }

        private Rect? ResizeSelection(Rect start, string handle, double dx, double dy, double W, double H)
        {
            const double Min = 8;
            double l = start.Left, t = start.Top, r = start.Right, b = start.Bottom;
            bool west = handle.Contains('W'), east = handle.Contains('E');
            bool north = handle.Contains('N'), south = handle.Contains('S');

            if (west) l = Math.Clamp(l + dx, 0, r - Min);
            if (east) r = Math.Clamp(r + dx, l + Min, W);
            if (north) t = Math.Clamp(t + dy, 0, b - Min);
            if (south) b = Math.Clamp(b + dy, t + Min, H);

            if (CurrentCropRatio is not double ratio)
                return new Rect(l, t, r - l, b - t);

            double w = r - l, h = b - t;
            if (handle.Length == 2)
            {
                // Köşe: hangi eksende daha çok sürüklendiyse ona göre, karşı köşe sabit
                w = Math.Abs(dx) >= Math.Abs(dy) * ratio ? w : h * ratio;
                double maxW = west ? start.Right : W - start.Left;
                double maxH = north ? start.Bottom : H - start.Top;
                w = Math.Min(w, Math.Min(maxW, maxH * ratio));
                h = w / ratio;
                l = west ? start.Right - w : start.Left;
                t = north ? start.Bottom - h : start.Top;
            }
            else if (west || east)
            {
                // Yan kenar: dikey merkez sabit
                double cy = start.Top + start.Height / 2;
                double maxH = 2 * Math.Min(cy, H - cy);
                h = w / ratio;
                if (h > maxH) { h = maxH; w = h * ratio; }
                l = west ? start.Right - w : start.Left;
                t = cy - h / 2;
            }
            else
            {
                // Üst/alt kenar: yatay merkez sabit
                double cx = start.Left + start.Width / 2;
                double maxW = 2 * Math.Min(cx, W - cx);
                w = h * ratio;
                if (w > maxW) { w = maxW; h = w / ratio; }
                t = north ? start.Bottom - h : start.Top;
                l = cx - w / 2;
            }

            if (w < Min || h < Min)
                return null;
            return new Rect(l, t, w, h);
        }

        private void ApplyCrop()
        {
            if (current == null)
                return;
            int x = (int)Math.Round(cropPx.X), y = (int)Math.Round(cropPx.Y);
            int w = (int)Math.Round(cropPx.Width), h = (int)Math.Round(cropPx.Height);
            x = Math.Clamp(x, 0, current.PixelWidth - 1);
            y = Math.Clamp(y, 0, current.PixelHeight - 1);
            w = Math.Clamp(w, 1, current.PixelWidth - x);
            h = Math.Clamp(h, 1, current.PixelHeight - y);

            ExitMode();
            if (x == 0 && y == 0 && w == current.PixelWidth && h == current.PixelHeight)
                return;
            ApplyEdit(ImageProcessor.Crop(current, new Int32Rect(x, y, w, h)), refit: true);
        }

        #endregion

        #region Perspektif düzeltme

        private void CreateQuadHandles()
        {
            for (int i = 0; i < 4; i++)
            {
                var handle = new Ellipse
                {
                    Width = 20,
                    Height = 20,
                    Fill = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                    Stroke = Brushes.White,
                    StrokeThickness = 2,
                    Cursor = Cursors.SizeAll,
                    Tag = i,
                    ToolTip = new[] { "Sol üst", "Sağ üst", "Sağ alt", "Sol alt" }[i]
                };
                quadHandles[i] = handle;
                perspectiveCanvas.Children.Add(handle);
            }
        }

        private Point[] DefaultQuad()
        {
            double W = current?.PixelWidth ?? 1, H = current?.PixelHeight ?? 1;
            double mx = W * 0.08, my = H * 0.08;
            return new[] { new Point(mx, my), new Point(W - mx, my), new Point(W - mx, H - my), new Point(mx, H - my) };
        }

        private void SetQuad(Point[] corners)
        {
            for (int i = 0; i < 4; i++)
                quadPx[i] = corners[i];
            UpdateQuadVisuals();
        }

        private void UpdateQuadVisuals()
        {
            if (mode != EditMode.Perspective || current == null)
                return;

            double k = ViewScale;
            var v = quadPx.Select(p => new Point(p.X * k, p.Y * k)).ToArray();

            var quad = new StreamGeometry();
            using (StreamGeometryContext ctx = quad.Open())
            {
                ctx.BeginFigure(v[0], isFilled: true, isClosed: true);
                ctx.PolyLineTo(new[] { v[1], v[2], v[3] }, isStroked: true, isSmoothJoin: false);
            }
            quad.Freeze();

            perspectiveOutline.Data = quad;
            perspectiveMask.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, imageControl.ActualWidth, imageControl.ActualHeight)), quad);

            // Dörtgenin içinde, düzeltilmiş sonucun nasıl hizalanacağını gösteren ızgara
            var grid = new GeometryGroup();
            for (int i = 1; i <= 3; i++)
            {
                double t = i / 4.0;
                grid.Children.Add(new LineGeometry(Lerp(v[0], v[1], t), Lerp(v[3], v[2], t)));
                grid.Children.Add(new LineGeometry(Lerp(v[0], v[3], t), Lerp(v[1], v[2], t)));
            }
            perspectiveGrid.Data = grid;

            for (int i = 0; i < 4; i++)
            {
                Canvas.SetLeft(quadHandles[i], v[i].X - quadHandles[i].Width / 2);
                Canvas.SetTop(quadHandles[i], v[i].Y - quadHandles[i].Height / 2);
            }
        }

        private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        private void PerspectiveCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (current == null)
                return;

            double k = ViewScale;
            Point p = e.GetPosition(perspectiveCanvas);
            if ((e.OriginalSource as FrameworkElement)?.Tag is int index)
            {
                quadDragIndex = index;
            }
            else
            {
                // Boş bir yere tıklanırsa en yakın köşe oraya taşınır
                var px = new Point(p.X / k, p.Y / k);
                quadDragIndex = Enumerable.Range(0, 4).OrderBy(i => (quadPx[i] - px).LengthSquared).First();
                MoveQuadCorner(p);
            }
            perspectiveCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void PerspectiveCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (quadDragIndex < 0 || !perspectiveCanvas.IsMouseCaptured)
                return;
            MoveQuadCorner(e.GetPosition(perspectiveCanvas));
        }

        private void PerspectiveCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            quadDragIndex = -1;
            perspectiveCanvas.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void MoveQuadCorner(Point viewPoint)
        {
            if (current == null || quadDragIndex < 0)
                return;
            double k = ViewScale;
            quadPx[quadDragIndex] = new Point(
                Math.Clamp(viewPoint.X / k, 0, current.PixelWidth),
                Math.Clamp(viewPoint.Y / k, 0, current.PixelHeight));
            UpdateQuadVisuals();
        }

        private async Task ApplyPerspectiveAsync()
        {
            if (current == null || mode != EditMode.Perspective)
                return;

            Point[] corners = ImageProcessor.OrderCorners(quadPx);
            if (!ImageProcessor.IsConvexQuad(corners))
            {
                MessageBox.Show(this, "Köşeler geçerli bir dörtgen oluşturmuyor. Köşeleri belgenin dört köşesine yerleştirin.",
                    "Perspektif düzelt", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ExitMode();
            await RunBusyAsync("Perspektif düzeltiliyor…", src => ImageProcessor.PerspectiveCorrect(src, corners), refit: true);
        }

        private void Perspective_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Perspective);
        private async void ApplyPerspective_Click(object sender, RoutedEventArgs e) => await ApplyPerspectiveAsync();
        private void PerspectiveReset_Click(object sender, RoutedEventArgs e) => SetQuad(DefaultQuad());

        private void PerspectiveDetect_Click(object sender, RoutedEventArgs e)
        {
            if (current == null)
                return;
            Point[]? detected = ImageProcessor.DetectDocument(current);
            if (detected != null)
                SetQuad(detected);
            else
                MessageBox.Show(this, "Belge kenarları otomatik bulunamadı. Köşeleri elle yerleştirin.",
                    "Perspektif düzelt", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #endregion

        #region Yeniden boyutlandırma

        private void ResizeWidth_TextChanged(object sender, TextChangedEventArgs e) =>
            SyncResizeText(txtWidth, txtHeight, widthChanged: true);

        private void ResizeHeight_TextChanged(object sender, TextChangedEventArgs e) =>
            SyncResizeText(txtHeight, txtWidth, widthChanged: false);

        private void SyncResizeText(TextBox source, TextBox target, bool widthChanged)
        {
            if (syncingResizeText || !lockResizeRatio || current == null)
                return;
            if (!int.TryParse(source.Text, out int value) || value <= 0)
                return;

            double ratio = (double)current.PixelWidth / current.PixelHeight;
            int other = (int)Math.Max(1, Math.Round(widthChanged ? value / ratio : value * ratio));
            syncingResizeText = true;
            target.Text = other.ToString();
            syncingResizeText = false;
        }

        private void LockRatio_Click(object sender, RoutedEventArgs e)
        {
            lockResizeRatio = !lockResizeRatio;
            btnLockRatio.Tag = lockResizeRatio ? "active" : null;
            if (lockResizeRatio)
                SyncResizeText(txtWidth, txtHeight, widthChanged: true);
        }

        private void ResizePercent_Click(object sender, RoutedEventArgs e)
        {
            if (current == null || sender is not Button { Tag: string tag } ||
                !double.TryParse(tag, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double factor))
                return;

            syncingResizeText = true;
            txtWidth.Text = Math.Max(1, (int)Math.Round(current.PixelWidth * factor)).ToString();
            txtHeight.Text = Math.Max(1, (int)Math.Round(current.PixelHeight * factor)).ToString();
            syncingResizeText = false;
        }

        private async Task ApplyResizeAsync()
        {
            if (current == null)
                return;
            if (!int.TryParse(txtWidth.Text, out int w) || !int.TryParse(txtHeight.Text, out int h) ||
                w < 1 || h < 1 || w > 30000 || h > 30000 || (long)w * h > 200_000_000)
            {
                MessageBox.Show(this, "Geçerli bir boyut girin (1 - 30000 px).", "Yeniden boyutlandır",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ExitMode();
            if (w == current.PixelWidth && h == current.PixelHeight)
                return;
            await RunBusyAsync("Yeniden boyutlandırılıyor…", src => ImageProcessor.Resize(src, w, h), refit: true);
        }

        #endregion

        #region Olay işleyicileri

        private void Open_Click(object sender, RoutedEventArgs e) => ShowOpenDialog();
        private void Save_Click(object sender, RoutedEventArgs e) => SaveAs();
        private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
        private void Redo_Click(object sender, RoutedEventArgs e) => Redo();
        private void RotateLeft_Click(object sender, RoutedEventArgs e) => RotateLeft();
        private void RotateRight_Click(object sender, RoutedEventArgs e) => RotateRight();
        private void Flip_Click(object sender, RoutedEventArgs e) => Flip();

        private void RotateLeft()
        {
            if (current == null || isBusy) return;
            ExitMode();
            ApplyEdit(ImageProcessor.Rotate(current, 270), refit: true);
        }

        private void RotateRight()
        {
            if (current == null || isBusy) return;
            ExitMode();
            ApplyEdit(ImageProcessor.Rotate(current, 90), refit: true);
        }

        private void Flip()
        {
            if (current == null || isBusy) return;
            ExitMode();
            ApplyEdit(ImageProcessor.FlipHorizontal(current), refit: false);
        }

        private void Crop_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Crop);
        private void Resize_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Resize);
        private void ApplyCrop_Click(object sender, RoutedEventArgs e) => ApplyCrop();
        private async void ApplyResize_Click(object sender, RoutedEventArgs e) => await ApplyResizeAsync();
        private void CancelMode_Click(object sender, RoutedEventArgs e) => ExitMode();
        private async void Enhance_Click(object sender, RoutedEventArgs e) => await EnhanceAsync();

        private async Task EnhanceAsync()
        {
            ExitMode();
            await RunBusyAsync("Belge rengi geliştiriliyor…", ImageProcessor.EnhanceDocument, refit: false);
        }

        private void Fit_Click(object sender, RoutedEventArgs e) => FitWindowToImage(keepCenter: true);
        private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Açılır panellerdeki boş alana tıklamak pencereyi sürüklemesin
            if (isBusy || helpOverlay.IsVisible || IsOverPopup())
                return;

            if (e.ClickCount == 2)
            {
                // Resme çift tıklama: aç · çerçeveye / şeritlere çift tıklama: tam ekran
                if (stage.IsMouseOver)
                {
                    if (mode == EditMode.None)
                        ShowOpenDialog();
                }
                else if (!IsOverToolbar(e.GetPosition(this)))
                {
                    ToggleMaximize();
                }
                e.Handled = true;
                return;
            }

            if (mode is EditMode.Crop or EditMode.Perspective or EditMode.Markup && stage.IsMouseOver)
                return;

            if (!isMaximized && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch (InvalidOperationException) { }
            }
        }

        /// <summary>
        /// Nokta bir butonun ya da araç çubuğunun üstünde mi? Devre dışı butonlar (ör. son adımı geri alınca
        /// kapanan "Geri al") tıklamayı almaz ve olay pencereye düşer; VisualTreeHelper devre dışı öğeleri de bulur.
        /// </summary>
        private bool IsOverToolbar(Point point)
        {
            var panelStyle = (Style)FindResource("FloatingPanel");
            for (DependencyObject? d = VisualTreeHelper.HitTest(this, point)?.VisualHit; d != null;
                 d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is ButtonBase || (d is Border border && border.Style == panelStyle))
                    return true;
            }
            return false;
        }

        private bool IsOverPopup() =>
            (settingsPopup.IsOpen && settingsPopup.Child.IsMouseOver) ||
            (snipPopup.IsOpen && snipPopup.Child.IsMouseOver);

        private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (isBusy || IsOverPopup())
                return;
            // Çentikli farede 1 çentik = %15; hassas touchpad'lerin küçük adımları orantılı işlenir
            Point p = e.GetPosition(stage);
            ZoomBy(Math.Pow(ZoomPerNotch, e.Delta / WheelNotch), new Point(StageOrigin.X + p.X, StageOrigin.Y + p.Y));
            e.Handled = true;
        }

        private void Placeholder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (!isBusy)
                ShowOpenDialog();
        }

        private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (isBusy)
            {
                e.Handled = true;
                return;
            }

            ModifierKeys mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool plain = (mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0;

            // Metin kutusunda yazarken yalnızca Enter/Esc'yi yakala
            if (Keyboard.FocusedElement is TextBox)
            {
                if (e.Key == Key.Enter) { e.Handled = true; await ApplyResizeAsync(); }
                else if (e.Key == Key.Escape) { e.Handled = true; ExitMode(); }
                return;
            }

            if (helpOverlay.IsVisible)
            {
                if (e.Key is Key.Escape or Key.F1)
                    ShowHelp(false);
                e.Handled = true;
                return;
            }

            // İşaretleme moduna özel tuşlar
            if (mode == EditMode.Markup && HandleMarkupKey(e.Key, ctrl, plain))
            {
                e.Handled = true;
                return;
            }

            e.Handled = true;
            switch (e.Key)
            {
                // Dosya
                case Key.O when ctrl: ShowOpenDialog(); break;
                case Key.S when ctrl: SaveAs(); break;
                case Key.N when ctrl: StartSnip(null); break;
                case Key.C when ctrl: CopyToClipboard(); break;
                case Key.V when ctrl: PasteFromClipboard(); break;
                case Key.Z when ctrl: Undo(); break;
                case Key.Y when ctrl: Redo(); break;

                // Görünüm
                case Key.D0 when ctrl:
                case Key.NumPad0 when ctrl:
                case Key.F when plain && HasImage && mode == EditMode.None: FitWindowToImage(keepCenter: true); break;
                case Key.D1 when ctrl:
                case Key.NumPad1 when ctrl: ZoomTo(1); break;
                case Key.OemPlus when ctrl || plain:
                case Key.Add: ZoomBy(ZoomStepKeyboard); break;
                case Key.OemMinus when ctrl || plain:
                case Key.Subtract: ZoomBy(1 / ZoomStepKeyboard); break;
                case Key.F11: ToggleMaximize(); break;
                case Key.F1: ShowHelp(true); break;
                case Key.Left when mode == EditMode.None: Navigate(-1); break;
                case Key.Right when mode == EditMode.None: Navigate(1); break;

                // Düzenleme (tek tuş)
                case Key.C when plain && mode != EditMode.Crop: EnterMode(EditMode.Crop); break;
                case Key.P when plain: EnterMode(EditMode.Perspective); break;
                case Key.M when plain: EnterMode(EditMode.Markup); break;
                case Key.B when plain: EnterMode(EditMode.Resize); break;
                case Key.E when plain && mode == EditMode.None: await EnhanceAsync(); break;
                case Key.R when plain && shift:
                case Key.L when plain: RotateLeft(); break;
                case Key.R when plain: RotateRight(); break;
                case Key.H when plain: Flip(); break;

                case Key.Enter when mode == EditMode.Crop: ApplyCrop(); break;
                case Key.Enter when mode == EditMode.Perspective: await ApplyPerspectiveAsync(); break;
                case Key.Enter when mode == EditMode.Markup: ApplyMarkup(); break;
                case Key.Escape:
                    if (mode != EditMode.None) ExitMode();
                    else if (isMaximized) ToggleMaximize();
                    break;
                default: e.Handled = false; break;
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(ImageProcessor.IsSupported)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (isBusy || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
                return;
            string? file = files.FirstOrDefault(ImageProcessor.IsSupported);
            if (file != null && ConfirmDiscardChanges())
                OpenFile(file);
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (isBusy)
            {
                e.Cancel = true;
                return;
            }

            // Kapat düğmesi: sistem tepsisine gizlen (resim ve değişiklikler korunur)
            if (!exitRequested && settings.CloseToTray && tray != null)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            if (!ConfirmDiscardChanges())
            {
                e.Cancel = true;
                exitRequested = false;
                return;
            }
            DisposeTray();
        }

        #endregion
    }
}
