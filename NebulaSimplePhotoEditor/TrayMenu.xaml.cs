using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Temaya uyan sistem tepsisi menüsü. İmlecin yanında, çalışma alanının içinde açılır;
    /// odak kaybolunca, Esc ile veya bir öğe seçilince kapanır.
    /// </summary>
    public partial class TrayMenu : Window
    {
        private readonly Action<SnipMode> snip;
        private readonly Action show, open, settings, exit;
        private readonly SnipMode current;
        private bool closing;

        internal TrayMenu(SnipMode current, Action<SnipMode> snip, Action show, Action open, Action settings, Action exit)
        {
            InitializeComponent();
            this.snip = snip;
            this.show = show;
            this.open = open;
            this.settings = settings;
            this.exit = exit;
            this.current = current;

            snipRectangle.SetMode(SnipMode.Rectangle);
            snipFreeForm.SetMode(SnipMode.FreeForm);
            snipWindow.SetMode(SnipMode.Window);
            snipFullScreen.SetMode(SnipMode.FullScreen);
            ModeButton(current).IsDefault = true;

            Deactivated += (_, _) => SafeClose();
            PreviewKeyDown += OnPreviewKeyDown;
        }

        /// <summary>Menüyü imlecin konumunda (fiziksel piksel) açar.</summary>
        public void ShowAt(Forms.Screen screen, System.Drawing.Point cursor)
        {
            // Önce görünmez yerleştirip ölç, sonra çalışma alanına sığacak şekilde konumla
            Left = -32000;
            Top = -32000;
            Show();
            UpdateLayout();

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;
            System.Drawing.Rectangle wa = screen.WorkingArea;
            double w = ActualWidth, h = ActualHeight;
            double cx = cursor.X / sx, cy = cursor.Y / sy;
            double left = wa.Left / sx, top = wa.Top / sy, right = wa.Right / sx, bottom = wa.Bottom / sy;

            // Kenardaki gölge boşluğu (12) imlece yapışmasın diye hesaba katılır
            const double shadow = 12;
            double x = cx + w - shadow > right ? cx - w + shadow : cx - shadow;
            double y = cy + h - shadow > bottom ? cy - h + shadow : cy - shadow;
            Left = Math.Clamp(x, left - shadow, Math.Max(left - shadow, right - w + shadow));
            Top = Math.Clamp(y, top - shadow, Math.Max(top - shadow, bottom - h + shadow));

            Activate();
            ModeButton(current).Focus();
        }

        private Button ModeButton(SnipMode mode) => mode switch
        {
            SnipMode.FreeForm => snipFreeForm,
            SnipMode.Window => snipWindow,
            SnipMode.FullScreen => snipFullScreen,
            _ => snipRectangle
        };

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    SafeClose();
                    e.Handled = true;
                    break;
                // Menüde gösterilen kısayollar
                case Key.D1: case Key.NumPad1: Run(() => snip(SnipMode.FreeForm)); e.Handled = true; break;
                case Key.D2: case Key.NumPad2: Run(() => snip(SnipMode.Rectangle)); e.Handled = true; break;
                case Key.D3: case Key.NumPad3: Run(() => snip(SnipMode.Window)); e.Handled = true; break;
                case Key.D4: case Key.NumPad4: Run(() => snip(SnipMode.FullScreen)); e.Handled = true; break;
                case Key.G: Run(show); e.Handled = true; break;
                case Key.O: Run(open); e.Handled = true; break;
                case Key.A: Run(settings); e.Handled = true; break;
                case Key.Q: Run(exit); e.Handled = true; break;
                case Key.Down:
                case Key.Up:
                    if (Keyboard.FocusedElement is UIElement focused)
                        focused.MoveFocus(new TraversalRequest(e.Key == Key.Down
                            ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>Menüyü kapatıp eylemi sonra çalıştırır (menü penceresi eylemin önünde kalmasın).</summary>
        private void Run(Action action)
        {
            SafeClose();
            Dispatcher.BeginInvoke(action, System.Windows.Threading.DispatcherPriority.Background);
        }

        private void Snip_Click(object sender, RoutedEventArgs e)
        {
            SnipMode mode = ((Button)sender).Mode();
            Run(() => snip(mode));
        }

        private void Show_Click(object sender, RoutedEventArgs e) => Run(show);
        private void Open_Click(object sender, RoutedEventArgs e) => Run(open);
        private void Settings_Click(object sender, RoutedEventArgs e) => Run(settings);
        private void Exit_Click(object sender, RoutedEventArgs e) => Run(exit);

        private void SafeClose()
        {
            if (closing)
                return;
            closing = true;
            Close();
        }
    }

    public partial class TrayMenu
    {
        /// <summary>Menü satırında sağda gösterilen kısayol tuşu.</summary>
        public static readonly DependencyProperty HintProperty =
            DependencyProperty.RegisterAttached("Hint", typeof(string), typeof(TrayMenu), new PropertyMetadata(""));

        public static string GetHint(DependencyObject d) => (string)d.GetValue(HintProperty);
        public static void SetHint(DependencyObject d, string value) => d.SetValue(HintProperty, value);
    }

    /// <summary>Menü butonlarına alıntı modunu iliştirir (Tag ikon glifi için kullanıldığından).</summary>
    internal static class TrayMenuModeExtensions
    {
        private static readonly DependencyProperty ModeProperty =
            DependencyProperty.RegisterAttached("Mode", typeof(SnipMode), typeof(TrayMenuModeExtensions));

        public static void SetMode(this Button button, SnipMode mode) => button.SetValue(ModeProperty, mode);
        public static SnipMode Mode(this Button button) => (SnipMode)button.GetValue(ModeProperty);
    }
}
