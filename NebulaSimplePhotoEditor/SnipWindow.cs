using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Windows 7 Ekran Alıntısı Aracı benzeri seçim katmanı: dondurulmuş ekran görüntüsünün üstüne
    /// beyaz bir perde çekilir; serbest biçim, dikdörtgen ya da pencere seçilir.
    /// Üstte mod değiştirme çubuğu vardır (1-4 tuşları), Esc iptal eder.
    /// </summary>
    internal sealed class SnipWindow : Window
    {
        private readonly BitmapSource screen;
        private readonly Int32Rect area;          // sanal ekran, fiziksel piksel
        private readonly double scale;            // piksel / DIP
        private readonly List<Int32Rect> windows;
        private SnipMode mode;

        private readonly Canvas canvas = new();
        private readonly Path dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), IsHitTestVisible = false };
        private readonly Path outline = new() { Stroke = new SolidColorBrush(Color.FromRgb(0xE8, 0x11, 0x23)), StrokeThickness = 2, IsHitTestVisible = false };
        private readonly Border sizeLabel = new()
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        private readonly TextBlock sizeText = new() { Foreground = Brushes.White, FontSize = 11 };
        private readonly Border toolbar;
        private readonly TextBlock hint = new();

        private bool dragging;
        private Point dragStart;
        private readonly List<Point> freePoints = new();
        private Int32Rect? hoverWindow;

        public BitmapSource? Result { get; private set; }

        private SnipWindow(BitmapSource screen, Int32Rect area, double scale, SnipMode mode)
        {
            this.screen = screen;
            this.area = area;
            this.scale = scale;
            this.mode = mode;
            windows = ScreenCapture.VisibleWindows();

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.X / scale;
            Top = area.Y / scale;
            Width = area.Width / scale;
            Height = area.Height / scale;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            UseLayoutRounding = true;

            var image = new Image { Source = screen, Width = Width, Height = Height, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            canvas.Children.Add(image);
            canvas.Children.Add(dim);
            canvas.Children.Add(outline);
            sizeLabel.Child = sizeText;
            canvas.Children.Add(sizeLabel);

            toolbar = BuildToolbar();
            canvas.Children.Add(toolbar);
            Content = canvas;

            UpdateDim(null);
            Loaded += (_, _) =>
            {
                PositionToolbar();
                Activate();
                Focus();
            };
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            KeyDown += OnKeyDown;
            Deactivated += (_, _) => { if (IsVisible && !dragging) Activate(); };
        }

        /// <summary>Seçim katmanını açar; kullanıcı iptal ederse null döner.</summary>
        public static BitmapSource? Run(BitmapSource screen, Int32Rect area, double scale, SnipMode mode)
        {
            var window = new SnipWindow(screen, area, scale, mode);
            window.ShowDialog();
            return window.Result;
        }

        #region Araç çubuğu

        private Border BuildToolbar()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            (SnipMode Mode, string Glyph, string Text)[] modes =
            {
                (SnipMode.FreeForm, "", "Serbest biçim"),
                (SnipMode.Rectangle, "", "Dikdörtgen"),
                (SnipMode.Window, "", "Pencere"),
                (SnipMode.FullScreen, "", "Tam ekran"),
            };
            for (int i = 0; i < modes.Length; i++)
            {
                var (m, glyph, text) = modes[i];
                var radio = new RadioButton
                {
                    Style = (Style)FindResource("ChipRadio"),
                    GroupName = "snipmode",
                    IsChecked = m == mode,
                    ToolTip = $"{text} ({i + 1})",
                    Content = IconText(glyph, text)
                };
                radio.Checked += (_, _) => SetMode(m);
                panel.Children.Add(radio);
            }
            panel.Children.Add(new Rectangle { Style = (Style)FindResource("PanelSeparator"), Width = 1 });

            hint.Style = (Style)FindResource("PanelLabel");
            hint.Margin = new Thickness(8, 0, 8, 0);
            panel.Children.Add(hint);

            var cancel = new Button { Style = (Style)FindResource("ToolButton"), Content = "", Width = 32, Height = 32, ToolTip = "İptal (Esc)" };
            cancel.Click += (_, _) => Close();
            panel.Children.Add(cancel);

            UpdateHint();
            return new Border { Style = (Style)FindResource("FloatingPanel"), Child = panel, Cursor = Cursors.Arrow };
        }

        private static StackPanel IconText(string glyph, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        private void PositionToolbar()
        {
            toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // Ana monitörün üst ortası
            double primaryLeft = -area.X / scale, primaryTop = -area.Y / scale;
            Canvas.SetLeft(toolbar, primaryLeft + (SystemParameters.PrimaryScreenWidth - toolbar.DesiredSize.Width) / 2);
            Canvas.SetTop(toolbar, primaryTop + 18);
        }

        private void UpdateHint() => hint.Text = mode switch
        {
            SnipMode.FreeForm => "Alıntılamak istediğiniz alanın çevresini çizin",
            SnipMode.Window => "Alıntılamak istediğiniz pencereye tıklayın",
            _ => "Alıntılamak istediğiniz alanı sürükleyerek seçin"
        } + "  ·  Esc: iptal";

        private void SetMode(SnipMode newMode)
        {
            mode = newMode;
            if (mode == SnipMode.FullScreen)
            {
                Result = screen;
                Close();
                return;
            }
            dragging = false;
            freePoints.Clear();
            hoverWindow = null;
            outline.Data = null;
            sizeLabel.Visibility = Visibility.Collapsed;
            UpdateDim(null);
            UpdateHint();
            PositionToolbar();
        }

        #endregion

        #region Seçim

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.D1: case Key.NumPad1: SelectModeChip(0); break;
                case Key.D2: case Key.NumPad2: SelectModeChip(1); break;
                case Key.D3: case Key.NumPad3: SelectModeChip(2); break;
                case Key.D4: case Key.NumPad4: SelectModeChip(3); break;
                default: return;
            }
            e.Handled = true;
        }

        private void SelectModeChip(int index)
        {
            if (toolbar.Child is StackPanel panel && panel.Children[index] is RadioButton radio)
                radio.IsChecked = true;
        }

        private bool IsOverToolbar(MouseEventArgs e) => toolbar.IsMouseOver;

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (IsOverToolbar(e))
                return;
            Point p = e.GetPosition(canvas);

            if (mode == SnipMode.Window)
            {
                if (hoverWindow is Int32Rect w)
                    Finish(CropPixels(w));
                return;
            }

            dragging = true;
            dragStart = p;
            freePoints.Clear();
            freePoints.Add(p);
            toolbar.Visibility = Visibility.Hidden;
            CaptureMouse();
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            Point p = e.GetPosition(canvas);

            if (mode == SnipMode.Window)
            {
                if (IsOverToolbar(e))
                    return;
                Int32Rect? found = WindowAt(p);
                if (!Equals(found, hoverWindow))
                {
                    hoverWindow = found;
                    Rect? r = found is Int32Rect w ? ToDip(w) : null;
                    UpdateDim(r is Rect rr ? new RectangleGeometry(rr) : null);
                    outline.Data = r is Rect r2 ? new RectangleGeometry(r2) : null;
                }
                return;
            }

            if (!dragging)
                return;

            if (mode == SnipMode.Rectangle)
            {
                Rect r = new(dragStart, p);
                Geometry g = new RectangleGeometry(r);
                UpdateDim(g);
                outline.Data = g;
                sizeText.Text = $"{Math.Round(r.Width * scale)} × {Math.Round(r.Height * scale)}";
                sizeLabel.Visibility = Visibility.Visible;
                Canvas.SetLeft(sizeLabel, r.X);
                Canvas.SetTop(sizeLabel, r.Y >= 26 ? r.Y - 24 : r.Bottom + 4);
            }
            else
            {
                if ((p - freePoints[^1]).LengthSquared < 4)
                    return;
                freePoints.Add(p);
                outline.Data = FreeGeometry(closed: false);
            }
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!dragging)
                return;
            dragging = false;
            ReleaseMouseCapture();
            Point p = e.GetPosition(canvas);

            if (mode == SnipMode.Rectangle)
            {
                Rect r = new(dragStart, p);
                if (r.Width * scale >= 4 && r.Height * scale >= 4)
                {
                    Finish(CropPixels(ToPixels(r)));
                    return;
                }
            }
            else if (mode == SnipMode.FreeForm && freePoints.Count >= 3)
            {
                BitmapSource? free = CropFreeForm();
                if (free != null)
                {
                    Finish(free);
                    return;
                }
            }

            // Geçersiz (çok küçük) seçim: yeniden dene
            freePoints.Clear();
            outline.Data = null;
            sizeLabel.Visibility = Visibility.Collapsed;
            UpdateDim(null);
            toolbar.Visibility = Visibility.Visible;
        }

        private void Finish(BitmapSource? result)
        {
            if (result == null)
                return;
            Result = result;
            Close();
        }

        /// <summary>Perdeyi çizer; seçili alan (varsa) perdeden oyulur.</summary>
        private void UpdateDim(Geometry? hole)
        {
            Geometry all = new RectangleGeometry(new Rect(0, 0, Width, Height));
            dim.Data = hole == null ? all : new CombinedGeometry(GeometryCombineMode.Exclude, all, hole);
        }

        private Geometry FreeGeometry(bool closed)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(freePoints[0], isFilled: closed, isClosed: closed);
                ctx.PolyLineTo(freePoints.Skip(1).ToList(), isStroked: true, isSmoothJoin: true);
            }
            g.Freeze();
            return g;
        }

        private Int32Rect? WindowAt(Point dip)
        {
            int x = (int)(dip.X * scale) + area.X, y = (int)(dip.Y * scale) + area.Y;
            foreach (Int32Rect w in windows)
            {
                if (x >= w.X && x < w.X + w.Width && y >= w.Y && y < w.Y + w.Height)
                    return w;
            }
            return null;
        }

        private Rect ToDip(Int32Rect px) =>
            new((px.X - area.X) / scale, (px.Y - area.Y) / scale, px.Width / scale, px.Height / scale);

        private Int32Rect ToPixels(Rect dip) => new(
            (int)Math.Round(dip.X * scale) + area.X, (int)Math.Round(dip.Y * scale) + area.Y,
            (int)Math.Round(dip.Width * scale), (int)Math.Round(dip.Height * scale));

        /// <summary>Sanal ekran pikselindeki dikdörtgeni dondurulmuş görüntüden keser.</summary>
        private BitmapSource? CropPixels(Int32Rect px)
        {
            int x0 = Math.Max(px.X - area.X, 0), y0 = Math.Max(px.Y - area.Y, 0);
            int x1 = Math.Min(px.X - area.X + px.Width, area.Width), y1 = Math.Min(px.Y - area.Y + px.Height, area.Height);
            if (x1 - x0 < 1 || y1 - y0 < 1)
                return null;
            return ImageProcessor.Crop(screen, new Int32Rect(x0, y0, x1 - x0, y1 - y0));
        }

        /// <summary>Serbest biçim: çizilen şeklin dışı saydam olur.</summary>
        private BitmapSource? CropFreeForm()
        {
            Geometry shape = FreeGeometry(closed: true);
            Rect bounds = shape.Bounds;
            Int32Rect px = ToPixels(bounds);
            BitmapSource? cropped = CropPixels(px);
            if (cropped == null || cropped.PixelWidth < 4 || cropped.PixelHeight < 4)
                return null;

            // Şekli kesilmiş resmin piksel koordinatlarına taşı
            var transform = new TransformGroup();
            transform.Children.Add(new TranslateTransform(-bounds.X, -bounds.Y));
            transform.Children.Add(new ScaleTransform(scale, scale));
            Geometry clip = shape.Clone();
            clip.Transform = transform;

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.PushClip(clip);
                dc.DrawImage(cropped, new Rect(0, 0, cropped.PixelWidth, cropped.PixelHeight));
                dc.Pop();
            }
            var target = new RenderTargetBitmap(cropped.PixelWidth, cropped.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            return ImageProcessor.ToBgra32(target);
        }

        #endregion
    }
}
