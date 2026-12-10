using System.Runtime.InteropServices;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Windows 10/11 pencere arkası bulanıklığı (buzlu cam). Bulanıklık tüm pencere dikdörtgenine
    /// uygulanır; renk tonu WPF tarafında yarı saydam çerçeve fırçasıyla verilir.
    /// </summary>
    internal static class WindowEffects
    {
        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_DISABLED = 0;
        // Akrilik (4) Windows 10'da katmanlı pencereleri sürüklerken takılma yapar; klasik bulanıklık akıcıdır.
        private const int ACCENT_ENABLE_BLURBEHIND = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        public static void SetBlurBehind(IntPtr hwnd, bool enable)
        {
            var accent = new AccentPolicy { AccentState = enable ? ACCENT_ENABLE_BLURBEHIND : ACCENT_DISABLED };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            catch (Exception)
            {
                // Desteklenmeyen sistemlerde buzlu cam yerine düz yarı saydam çerçeve kalır.
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }
}
