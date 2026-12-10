using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NebulaSimplePhotoEditor
{
    internal enum SnipMode { FreeForm, Rectangle, Window, FullScreen }

    /// <summary>Ekran görüntüsü alma ve pencere listesi (fiziksel piksel koordinatları).</summary>
    internal static class ScreenCapture
    {
        /// <summary>Tüm monitörleri kapsayan sanal ekran.</summary>
        public static Int32Rect VirtualScreen => new(
            NativeMethods.GetSystemMetrics(76), NativeMethods.GetSystemMetrics(77),
            NativeMethods.GetSystemMetrics(78), NativeMethods.GetSystemMetrics(79));

        public static BitmapSource Capture(Int32Rect area)
        {
            using var bmp = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(area.X, area.Y, 0, 0, new System.Drawing.Size(area.Width, area.Height),
                    System.Drawing.CopyPixelOperation.SourceCopy);
            }

            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, area.Width, area.Height),
                System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new byte[area.Width * area.Height * 4];
                for (int y = 0; y < area.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * area.Width * 4, area.Width * 4);
                // Ekran içeriği her zaman opaktır
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
                var result = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgra32, null, pixels, area.Width * 4);
                result.Freeze();
                return result;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        /// <summary>Görünür üst düzey pencerelerin dikdörtgenleri, en üstteki önce (z sırası).</summary>
        public static List<Int32Rect> VisibleWindows()
        {
            var result = new List<Int32Rect>();
            uint ownPid = (uint)Environment.ProcessId;
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                    return true;
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == ownPid)
                    return true;
                // Gizlenmiş (cloaked) UWP / sanal masaüstü pencerelerini atla
                if (NativeMethods.DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;
                if (NativeMethods.DwmGetWindowAttribute(hwnd, 9, out NativeMethods.RECT r, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) != 0)
                    return true;
                if (r.Width > 8 && r.Height > 8)
                    result.Add(new Int32Rect(r.Left, r.Top, r.Width, r.Height));
                return true;
            }, IntPtr.Zero);
            return result;
        }
    }
}
