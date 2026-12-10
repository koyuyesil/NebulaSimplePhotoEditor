using Microsoft.Win32;

namespace NebulaSimplePhotoEditor
{
    /// <summary>
    /// Windows açılışında başlatma (HKCU\...\Run). Açılışta uygulama pencere göstermeden tepside başlar.
    /// </summary>
    internal static class AutoStart
    {
        public const string TrayArgument = "--tray";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "NebulaSimplePhotoEditor";

        private static string Command => $"\"{Environment.ProcessPath}\" {TrayArgument}";

        public static bool IsEnabled
        {
            get
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(ValueName, Command);
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        /// <summary>Uygulama taşındıysa kayıttaki yolu güncel tutar.</summary>
        public static void RefreshPath()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key?.GetValue(ValueName) is string value && value != Command)
                    key.SetValue(ValueName, Command);
            }
            catch
            {
                // Kayıt defterine yazılamıyorsa mevcut kayıt kalır.
            }
        }
    }
}
