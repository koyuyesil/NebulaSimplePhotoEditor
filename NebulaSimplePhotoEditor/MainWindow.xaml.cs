using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace NebulaSimplePhotoEditor
{
    public partial class MainWindow : Window
    {
        private const double ShadowMargin = 24;
        private const double CornerRadius = 10;
        private const double MinContentWidth = 560;
        private const double MinContentHeight = 420;
        private const int MaxHistory = 30;

        private enum EditMode { None, Crop, Resize }

        // Görüntü durumu
        private BitmapSource? current;
        private BitmapSource? savedVersion;
        private string? currentPath;
        private readonly List<BitmapSource> undoHistory = new();
        private readonly List<BitmapSource> redoHistory = new();

        // Klasördeki diğer resimler (sol/sağ ok ile gezinme)
        private List<string> imageFiles = new();
        private int currentIndex = -1;

        // Görünüm durumu
        private double zoom = 1;
        private bool isMaximized;
        private Rect restoreBounds;
        private double restoreZoom;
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

        // Yeniden boyutlandırma durumu
        private bool lockResizeRatio = true;
        private bool syncingResizeText;

        private bool HasImage => current != null;
        private bool IsDirty => current != null && !ReferenceEquals(current, savedVersion);
        private BitmapSource? Displayed => imageControl.Source as BitmapSource;

        public MainWindow()
        {
            InitializeComponent();
            CreateCropHandles();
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
            var placeholder = new BitmapImage(new Uri("pack://application:,,,/NebulaSimplePhotoEditor;component/Resources/no_image.png"));
            placeholder.Freeze();
            imageControl.Source = placeholder;
            current = null;
            savedVersion = null;
            FitWindowToImage(keepCenter: false);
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

            string name = currentPath != null ? Path.GetFileNameWithoutExtension(currentPath) + "_duzenlenmis" : "resim";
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
            if (currentPath != null)
                dialog.InitialDirectory = Path.GetDirectoryName(currentPath);

            if (dialog.ShowDialog(this) != true)
                return false;

            try
            {
                ImageProcessor.Save(current, dialog.FileName);
                savedVersion = current;
                currentPath = dialog.FileName;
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
            chromeLayer.IsEnabled = false;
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
                chromeLayer.IsEnabled = true;
                UpdateUi();
            }
        }

        #endregion

        #region Pencere boyutu ve yakınlaştırma

        private void FitWindowToImage(bool keepCenter)
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return;

            Rect workArea = SystemParameters.WorkArea;
            if (isMaximized)
            {
                zoom = Math.Min(1, MaxZoom());
                ApplyZoom();
                return;
            }

            zoom = Math.Min(1, Math.Min(
                (workArea.Width * 0.85 - 2 * ShadowMargin) / bmp.PixelWidth,
                (workArea.Height * 0.85 - 2 * ShadowMargin) / bmp.PixelHeight));
            zoom = Math.Max(zoom, MinZoom());

            Point center = keepCenter
                ? new Point(Left + Width / 2, Top + Height / 2)
                : new Point(workArea.Left + workArea.Width / 2, workArea.Top + workArea.Height / 2);
            ApplyZoom(center);
        }

        private double MinZoom()
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return 0.01;
            return Math.Min(1, 48.0 / Math.Min(bmp.PixelWidth, bmp.PixelHeight));
        }

        private double MaxZoom()
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return 1;
            Rect workArea = SystemParameters.WorkArea;
            double availableW = isMaximized ? workArea.Width : workArea.Width - 2 * ShadowMargin;
            double availableH = isMaximized ? workArea.Height : workArea.Height - 2 * ShadowMargin;
            return Math.Min(availableW / bmp.PixelWidth, availableH / bmp.PixelHeight);
        }

        /// <summary>Resmi geçerli zoom değerinde gösterir ve pencereyi verilen merkeze göre boyutlandırır.</summary>
        private void ApplyZoom(Point? center = null)
        {
            BitmapSource? bmp = Displayed;
            if (bmp == null)
                return;

            imageControl.Width = Math.Max(1, bmp.PixelWidth * zoom);
            imageControl.Height = Math.Max(1, bmp.PixelHeight * zoom);
            UpdateInfo();

            if (isMaximized)
                return;

            Point c = center ?? new Point(Left + Width / 2, Top + Height / 2);
            Rect workArea = SystemParameters.WorkArea;
            double w = Math.Max(MinContentWidth, imageControl.Width) + 2 * ShadowMargin;
            double h = Math.Max(MinContentHeight, imageControl.Height) + 2 * ShadowMargin;

            Width = w;
            Height = h;
            // Pencereyi çalışma alanında tut (gölge kenar boşluğu dışarı taşabilir)
            Left = Math.Max(workArea.Left - ShadowMargin, Math.Min(c.X - w / 2, workArea.Right - w + ShadowMargin));
            Top = Math.Max(workArea.Top - ShadowMargin, Math.Min(c.Y - h / 2, workArea.Bottom - h + ShadowMargin));
        }

        private void ZoomBy(double factor)
        {
            if (Displayed == null)
                return;
            zoom = Math.Clamp(zoom * factor, MinZoom(), MaxZoom());
            ApplyZoom();
        }

        private void ToggleMaximize()
        {
            Rect workArea = SystemParameters.WorkArea;
            if (!isMaximized)
            {
                restoreBounds = new Rect(Left, Top, Width, Height);
                restoreZoom = zoom;
                isMaximized = true;
                rootGrid.Margin = new Thickness(0);
                shadowBorder.Visibility = Visibility.Collapsed;
                Left = workArea.Left;
                Top = workArea.Top;
                Width = workArea.Width;
                Height = workArea.Height;
                zoom = MaxZoom();
                ApplyZoom();
                btnMaximize.Content = "\uE923";
                btnMaximize.ToolTip = "Önceki boyut (F11)";
            }
            else
            {
                isMaximized = false;
                rootGrid.Margin = new Thickness(ShadowMargin);
                shadowBorder.Visibility = Visibility.Visible;
                zoom = Math.Clamp(restoreZoom, MinZoom(), MaxZoom());
                ApplyZoom(new Point(restoreBounds.Left + restoreBounds.Width / 2, restoreBounds.Top + restoreBounds.Height / 2));
                btnMaximize.Content = "\uE922";
                btnMaximize.ToolTip = "Ekranı kapla (F11)";
            }
        }

        private void ContentBorder_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double radius = isMaximized ? 0 : CornerRadius;
            contentBorder.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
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
            btnEnhance.IsEnabled = has;
            btnFit.IsEnabled = has;

            btnCrop.Tag = mode == EditMode.Crop ? "active" : null;
            btnResize.Tag = mode == EditMode.Resize ? "active" : null;
            cropPanel.Visibility = mode == EditMode.Crop ? Visibility.Visible : Visibility.Collapsed;
            resizePanel.Visibility = mode == EditMode.Resize ? Visibility.Visible : Visibility.Collapsed;
            cropCanvas.Visibility = mode == EditMode.Crop ? Visibility.Visible : Visibility.Collapsed;
            infoPill.Visibility = mode == EditMode.None ? Visibility.Visible : Visibility.Collapsed;

            string fileName = currentPath != null ? Path.GetFileName(currentPath) : "";
            Title = has ? $"{(IsDirty ? "• " : "")}{fileName} - Nebula" : "Nebula Simple Photo Editor";
            UpdateInfo();
        }

        private void UpdateInfo()
        {
            if (current == null)
            {
                infoText.Text = "Resim açmak için çift tıklayın, Ctrl+O'ya basın ya da dosyayı sürükleyip bırakın";
                return;
            }
            string fileName = currentPath != null ? Path.GetFileName(currentPath) : "";
            string position = imageFiles.Count > 1 && currentIndex >= 0 ? $"   ·   {currentIndex + 1}/{imageFiles.Count}" : "";
            infoText.Text = $"{(IsDirty ? "• " : "")}{fileName}   ·   {current.PixelWidth} × {current.PixelHeight}   ·   %{zoom * 100:0}{position}";
        }

        private void ShowChrome(bool show)
        {
            if (!show && (mode != EditMode.None || isBusy || !HasImage))
                return;
            chromeLayer.IsHitTestVisible = show;
            chromeLayer.BeginAnimation(OpacityProperty,
                new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 150 : 300)));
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
            }

            ShowChrome(true);
            UpdateUi();
        }

        private void ExitMode()
        {
            if (mode == EditMode.None)
                return;
            mode = EditMode.None;
            dragHandle = null;
            if (cropCanvas.IsMouseCaptured)
                cropCanvas.ReleaseMouseCapture();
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

        private void ImageControl_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCropVisuals();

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

        private void RotateLeft_Click(object sender, RoutedEventArgs e)
        {
            if (current == null) return;
            ExitMode();
            ApplyEdit(ImageProcessor.Rotate(current, 270), refit: true);
        }

        private void RotateRight_Click(object sender, RoutedEventArgs e)
        {
            if (current == null) return;
            ExitMode();
            ApplyEdit(ImageProcessor.Rotate(current, 90), refit: true);
        }

        private void Flip_Click(object sender, RoutedEventArgs e)
        {
            if (current == null) return;
            ExitMode();
            ApplyEdit(ImageProcessor.FlipHorizontal(current), refit: false);
        }

        private void Crop_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Crop);
        private void Resize_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Resize);
        private void ApplyCrop_Click(object sender, RoutedEventArgs e) => ApplyCrop();
        private async void ApplyResize_Click(object sender, RoutedEventArgs e) => await ApplyResizeAsync();
        private void CancelMode_Click(object sender, RoutedEventArgs e) => ExitMode();

        private async void Enhance_Click(object sender, RoutedEventArgs e)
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
            if (isBusy || mode == EditMode.Crop)
                return;

            if (e.ClickCount == 2)
            {
                ShowOpenDialog();
                return;
            }

            if (!isMaximized && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch (InvalidOperationException) { }
            }
        }

        private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (isBusy)
                return;
            ZoomBy(e.Delta > 0 ? 1.1 : 1 / 1.1);
            e.Handled = true;
        }

        private void Window_MouseEnter(object sender, MouseEventArgs e) => ShowChrome(true);
        private void Window_MouseLeave(object sender, MouseEventArgs e) => ShowChrome(false);

        private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (isBusy)
            {
                e.Handled = true;
                return;
            }

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

            // Metin kutusunda yazarken yalnızca Enter/Esc'yi yakala
            if (Keyboard.FocusedElement is TextBox)
            {
                if (e.Key == Key.Enter) { e.Handled = true; await ApplyResizeAsync(); }
                else if (e.Key == Key.Escape) { e.Handled = true; ExitMode(); }
                return;
            }

            e.Handled = true;
            switch (e.Key)
            {
                case Key.O when ctrl: ShowOpenDialog(); break;
                case Key.S when ctrl: SaveAs(); break;
                case Key.Z when ctrl: Undo(); break;
                case Key.Y when ctrl: Redo(); break;
                case Key.D0 when ctrl:
                case Key.NumPad0 when ctrl: FitWindowToImage(keepCenter: true); break;
                case Key.OemPlus when ctrl:
                case Key.Add when ctrl: ZoomBy(1.1); break;
                case Key.OemMinus when ctrl:
                case Key.Subtract when ctrl: ZoomBy(1 / 1.1); break;
                case Key.F11: ToggleMaximize(); break;
                case Key.Left: Navigate(-1); break;
                case Key.Right: Navigate(1); break;
                case Key.Enter when mode == EditMode.Crop: ApplyCrop(); break;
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
            if (isBusy || !ConfirmDiscardChanges())
                e.Cancel = true;
        }

        #endregion
    }
}
