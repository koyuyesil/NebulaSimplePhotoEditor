using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// İşaretleme (Windows 7 Ekran Alıntısı Aracı'ndaki gibi): kalem, vurgulayıcı, silgi.
    /// Çizerken Shift basılı tutulursa çizgi, harekete göre yatay ya da dikey eksende sabitlenir.
    /// Çizgiler resim pikseli koordinatında tutulur; "Uygula" ile resme işlenir (geri alınabilir).
    /// </summary>
    public partial class MainWindow
    {
        private enum MarkTool { Pen, Highlighter, Eraser }

        private sealed class InkStroke
        {
            public readonly List<Point> Points = new();
            public Color Color;
            public double Width;          // resim pikseli
            public bool Highlighter;
            public Path Visual = null!;
        }

        private const byte HighlighterAlpha = 0x6E;   // ~%43
        private const double HighlighterFactor = 4;   // vurgulayıcı kalemden bu kadar kalın

        private readonly List<InkStroke> inkStrokes = new();
        private MarkTool markTool = MarkTool.Pen;
        private Color penColor = Color.FromRgb(0xE8, 0x11, 0x23);
        private Color highlighterColor = Color.FromRgb(0xFF, 0xFF, 0x00);
        private double markWidth = 4;                 // ekran pikseli (o anki zoom'da görünen kalınlık)
        private InkStroke? activeStroke;
        private bool syncingMarkUi = true;     // XAML yüklenirken (IsChecked="True") olaylar yok sayılır

        // Shift ile eksen kilidi
        private Point? lockOrigin;
        private int lockPrefix;
        private int lockAxis;                         // 0: henüz belirlenmedi, 1: yatay, 2: dikey

        private void Markup_Click(object sender, RoutedEventArgs e) => EnterMode(EditMode.Markup);
        private void ApplyMarkup_Click(object sender, RoutedEventArgs e) => ApplyMarkup();
        private void UndoStroke_Click(object sender, RoutedEventArgs e) => UndoStroke();

        private void BeginMarkup()
        {
            inkStrokes.Clear();
            inkLayer.Children.Clear();
            UpdateInkScale();
            SyncMarkupUi();
            // Uzun ipucu: varsayılandan 1 sn fazla ekranda kalır
            ShowToast("K kalem · V vurgulayıcı · S silgi · 1/2/3 kalınlık · Shift: düz çizgi · Enter: uygula", extraMs: 1000);
        }

        private void EndMarkup()
        {
            activeStroke = null;
            lockOrigin = null;
            if (markupCanvas.IsMouseCaptured)
                markupCanvas.ReleaseMouseCapture();
            inkStrokes.Clear();
            inkLayer.Children.Clear();
            eraserCursor.Visibility = Visibility.Collapsed;
        }

        private void UpdateInkScale()
        {
            double k = ViewScale;
            inkScale.ScaleX = k;
            inkScale.ScaleY = k;
        }

        /// <summary>Araç / renk / kalınlık seçicilerini geçerli duruma eşitler.</summary>
        private void SyncMarkupUi()
        {
            syncingMarkUi = true;
            (markTool switch { MarkTool.Highlighter => toolHighlighter, MarkTool.Eraser => toolEraser, _ => toolPen }).IsChecked = true;
            Color active = markTool == MarkTool.Highlighter ? highlighterColor : penColor;
            foreach (RadioButton swatch in swatchPanel.Children.OfType<RadioButton>())
                swatch.IsChecked = swatch.Background is SolidColorBrush b && b.Color == active;
            swatchPanel.IsEnabled = markTool != MarkTool.Eraser;
            (markWidth switch { <= 2 => thinPen, >= 8 => thickPen, _ => mediumPen }).IsChecked = true;
            markupCanvas.Cursor = markTool == MarkTool.Eraser ? Cursors.None : Cursors.Pen;
            btnUndoStroke.IsEnabled = inkStrokes.Count > 0;
            syncingMarkUi = false;
        }

        private void MarkTool_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingMarkUi || sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out MarkTool tool))
                return;
            SetMarkTool(tool);
        }

        private void SetMarkTool(MarkTool tool)
        {
            bool changed = markTool != tool;
            markTool = tool;
            SyncMarkupUi();
            if (changed)
                ShowToast(tool switch
                {
                    MarkTool.Highlighter => "Vurgulayıcı (V) · Shift: düz çizgi · 1/2/3 kalınlık · Ctrl+Z: son çizgiyi geri al",
                    MarkTool.Eraser => "Silgi (S) · dokunduğunuz çizgiyi siler · Ctrl+Z: geri al",
                    _ => "Kalem (K) · Shift: düz çizgi · 1/2/3 kalınlık · Ctrl+Z: son çizgiyi geri al"
                });
        }

        private void Swatch_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingMarkUi || sender is not RadioButton { Background: SolidColorBrush brush })
                return;
            if (markTool == MarkTool.Highlighter)
                highlighterColor = brush.Color;
            else
                penColor = brush.Color;
            if (markTool == MarkTool.Eraser)
                markTool = MarkTool.Pen;
            SyncMarkupUi();
        }

        private void MarkWidth_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingMarkUi || sender is not RadioButton { Tag: string tag } || !double.TryParse(tag, out double w))
                return;
            markWidth = w;
        }

        /// <summary>İşaretleme modundaki tuşlar. İşlendiyse true döner.</summary>
        private bool HandleMarkupKey(Key key, bool ctrl, bool plain)
        {
            switch (key)
            {
                case Key.Z when ctrl: UndoStroke(); return true;
                case Key.K when plain: SetMarkTool(MarkTool.Pen); return true;
                case Key.V when plain: SetMarkTool(MarkTool.Highlighter); return true;
                case Key.S when plain: SetMarkTool(MarkTool.Eraser); return true;
                case Key.D1 when plain: markWidth = 2; break;
                case Key.D2 when plain: markWidth = 4; break;
                case Key.D3 when plain: markWidth = 8; break;
                default: return false;
            }
            SyncMarkupUi();
            return true;
        }

        #region Çizim

        private Point ToImagePoint(MouseEventArgs e)
        {
            Point v = e.GetPosition(markupCanvas);
            double k = ViewScale;
            return new Point(v.X / k, v.Y / k);
        }

        private void MarkupCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (current == null)
                return;
            markupCanvas.CaptureMouse();
            e.Handled = true;

            if (markTool == MarkTool.Eraser)
            {
                EraseAt(ToImagePoint(e));
                return;
            }

            bool highlighter = markTool == MarkTool.Highlighter;
            Color color = highlighter ? highlighterColor : penColor;
            var stroke = new InkStroke
            {
                Color = highlighter ? Color.FromArgb(HighlighterAlpha, color.R, color.G, color.B) : color,
                Width = markWidth * (highlighter ? HighlighterFactor : 1) / ViewScale,
                Highlighter = highlighter
            };
            stroke.Points.Add(ToImagePoint(e));
            stroke.Visual = new Path
            {
                Stroke = new SolidColorBrush(stroke.Color),
                StrokeThickness = stroke.Width,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = highlighter ? PenLineCap.Square : PenLineCap.Round,
                StrokeEndLineCap = highlighter ? PenLineCap.Square : PenLineCap.Round
            };
            inkLayer.Children.Add(stroke.Visual);
            activeStroke = stroke;
            lockOrigin = null;
            UpdateStrokeGeometry(stroke);
        }

        private void MarkupCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            Point p = ToImagePoint(e);

            if (markTool == MarkTool.Eraser)
            {
                Point v = e.GetPosition(markupCanvas);
                eraserCursor.Visibility = Visibility.Visible;
                Canvas.SetLeft(eraserCursor, v.X - eraserCursor.Width / 2);
                Canvas.SetTop(eraserCursor, v.Y - eraserCursor.Height / 2);
                if (e.LeftButton == MouseButtonState.Pressed && markupCanvas.IsMouseCaptured)
                    EraseAt(p);
                return;
            }
            eraserCursor.Visibility = Visibility.Collapsed;

            if (activeStroke is not InkStroke stroke || !markupCanvas.IsMouseCaptured)
                return;

            bool shift = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift);
            if (shift)
            {
                // Shift'e basıldığı andaki son noktadan itibaren düz çizgi: ilk belirgin harekete göre
                // yatay ya da dikey eksen seçilir ve Shift bırakılana kadar o eksende kalınır.
                if (lockOrigin == null)
                {
                    lockOrigin = stroke.Points[^1];
                    lockPrefix = stroke.Points.Count;
                    lockAxis = 0;
                }
                Point o = lockOrigin.Value;
                double dx = p.X - o.X, dy = p.Y - o.Y;
                if (lockAxis == 0 && Math.Sqrt(dx * dx + dy * dy) * ViewScale > 4)
                    lockAxis = Math.Abs(dx) >= Math.Abs(dy) ? 1 : 2;
                Point constrained = lockAxis switch
                {
                    1 => new Point(p.X, o.Y),
                    2 => new Point(o.X, p.Y),
                    _ => o
                };
                if (stroke.Points.Count > lockPrefix)
                    stroke.Points.RemoveRange(lockPrefix, stroke.Points.Count - lockPrefix);
                stroke.Points.Add(constrained);
            }
            else
            {
                lockOrigin = null;
                if ((p - stroke.Points[^1]).Length * ViewScale < 1)
                    return;
                stroke.Points.Add(p);
            }
            UpdateStrokeGeometry(stroke);
        }

        private void MarkupCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (activeStroke != null)
            {
                inkStrokes.Add(activeStroke);
                activeStroke = null;
            }
            lockOrigin = null;
            markupCanvas.ReleaseMouseCapture();
            btnUndoStroke.IsEnabled = inkStrokes.Count > 0;
            e.Handled = true;
        }

        private static void UpdateStrokeGeometry(InkStroke stroke) => stroke.Visual.Data = BuildGeometry(stroke);

        private static Geometry BuildGeometry(InkStroke stroke)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                Point first = stroke.Points[0];
                ctx.BeginFigure(first, isFilled: false, isClosed: false);
                if (stroke.Points.Count == 1)
                    ctx.LineTo(new Point(first.X + 0.01, first.Y), isStroked: true, isSmoothJoin: true);   // tek tıklama: nokta
                else
                    ctx.PolyLineTo(stroke.Points.Skip(1).ToList(), isStroked: true, isSmoothJoin: true);
            }
            g.Freeze();
            return g;
        }

        /// <summary>Silgi: dokunduğu çizgiyi tamamen siler (Windows 7'deki gibi).</summary>
        private void EraseAt(Point p)
        {
            double radius = eraserCursor.Width / 2 / ViewScale;
            for (int i = inkStrokes.Count - 1; i >= 0; i--)
            {
                InkStroke s = inkStrokes[i];
                double reach = radius + s.Width / 2;
                if (DistanceToPolyline(p, s.Points) <= reach)
                {
                    inkLayer.Children.Remove(s.Visual);
                    inkStrokes.RemoveAt(i);
                }
            }
            btnUndoStroke.IsEnabled = inkStrokes.Count > 0;
        }

        private static double DistanceToPolyline(Point p, List<Point> pts)
        {
            if (pts.Count == 1)
                return (p - pts[0]).Length;
            double best = double.MaxValue;
            for (int i = 1; i < pts.Count; i++)
            {
                Point a = pts[i - 1], b = pts[i];
                Vector ab = b - a;
                double t = ab.LengthSquared < 1e-9 ? 0 : Math.Clamp(Vector.Multiply(p - a, ab) / ab.LengthSquared, 0, 1);
                best = Math.Min(best, (p - (a + ab * t)).Length);
            }
            return best;
        }

        private void UndoStroke()
        {
            if (inkStrokes.Count == 0)
                return;
            inkLayer.Children.Remove(inkStrokes[^1].Visual);
            inkStrokes.RemoveAt(inkStrokes.Count - 1);
            btnUndoStroke.IsEnabled = inkStrokes.Count > 0;
        }

        /// <summary>Çizgileri resme işler (tek geri alma adımı).</summary>
        private void ApplyMarkup()
        {
            if (current == null || mode != EditMode.Markup)
                return;
            if (inkStrokes.Count == 0)
            {
                ExitMode();
                return;
            }

            BitmapSource source = current;
            int w = source.PixelWidth, h = source.PixelHeight;
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawImage(source, new Rect(0, 0, w, h));
                foreach (InkStroke s in inkStrokes)
                {
                    var pen = new Pen(new SolidColorBrush(s.Color), s.Width)
                    {
                        LineJoin = PenLineJoin.Round,
                        StartLineCap = s.Highlighter ? PenLineCap.Square : PenLineCap.Round,
                        EndLineCap = s.Highlighter ? PenLineCap.Square : PenLineCap.Round
                    };
                    dc.DrawGeometry(null, pen, BuildGeometry(s));
                }
            }
            var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            BitmapSource result = ImageProcessor.ToBgra32(target);

            ExitMode();
            ApplyEdit(result, refit: false);
            ShowToast("İşaretler resme eklendi · Ctrl+Z ile geri alabilirsiniz");
        }

        #endregion
    }
}
