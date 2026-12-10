using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Sistem tepsisi simgesi. Sol tık: son kullanılan modda ekran alıntısı; sağ tık: menü.
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly Forms.NotifyIcon notifyIcon;
        private readonly Drawing.Icon icon;

        public TrayIcon(Action<SnipMode?> snip, Action show, Action open, Action exit)
        {
            icon = AppIcon.CreateDrawingIcon(32);
            var menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add("Dikdörtgen alıntı", null, (_, _) => snip(SnipMode.Rectangle));
            menu.Items.Add("Serbest biçim alıntı", null, (_, _) => snip(SnipMode.FreeForm));
            menu.Items.Add("Pencere alıntısı", null, (_, _) => snip(SnipMode.Window));
            menu.Items.Add("Tam ekran alıntısı", null, (_, _) => snip(SnipMode.FullScreen));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Nebula'yı göster", null, (_, _) => show());
            menu.Items.Add("Resim aç…", null, (_, _) => open());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Çıkış", null, (_, _) => exit());
            ((Forms.ToolStripMenuItem)menu.Items[0]).Font =
                new Drawing.Font(menu.Font, Drawing.FontStyle.Bold);

            notifyIcon = new Forms.NotifyIcon
            {
                Icon = icon,
                Text = "Nebula · Tıkla: ekran alıntısı (Ctrl+PrtSc)",
                ContextMenuStrip = menu,
                Visible = true
            };
            notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                    snip(null);
            };
        }

        public void ShowBalloon(string title, string text) =>
            notifyIcon.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.Info);

        public void Dispose()
        {
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
            icon.Dispose();
        }
    }

    /// <summary>Uygulama simgesi: nebula gradyanlı yuvarlak üstünde makas kesiği "N".</summary>
    internal static class AppIcon
    {
        public static Drawing.Icon CreateDrawingIcon(int size)
        {
            using var bmp = Render(size);
            IntPtr hIcon = bmp.GetHicon();
            try
            {
                return (Drawing.Icon)Drawing.Icon.FromHandle(hIcon).Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }

        public static BitmapSource CreateImageSource(int size)
        {
            using var bmp = Render(size);
            IntPtr hBitmap = bmp.GetHbitmap(Drawing.Color.FromArgb(0, 0, 0, 0));
            try
            {
                BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private static Drawing.Bitmap Render(int size)
        {
            var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Drawing.Graphics.FromImage(bmp);
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Drawing.Color.Transparent);

            var rect = new Drawing.RectangleF(1, 1, size - 2, size - 2);
            using (var brush = new Drawing.Drawing2D.LinearGradientBrush(rect,
                       Drawing.Color.FromArgb(0x6F, 0xB6, 0xFF), Drawing.Color.FromArgb(0xFF, 0x80, 0xC8), 45f))
            {
                var blend = new Drawing.Drawing2D.ColorBlend
                {
                    Colors = new[] { Drawing.Color.FromArgb(0x6F, 0xB6, 0xFF), Drawing.Color.FromArgb(0xB3, 0x88, 0xFF), Drawing.Color.FromArgb(0xFF, 0x80, 0xC8) },
                    Positions = new[] { 0f, 0.5f, 1f }
                };
                brush.InterpolationColors = blend;
                g.FillEllipse(brush, rect);
            }

            using var font = new Drawing.Font("Segoe UI", size * 0.52f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            using var format = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
            g.DrawString("N", font, Drawing.Brushes.White, new Drawing.RectangleF(0, size * 0.02f, size, size), format);
            return bmp;
        }
    }
}
