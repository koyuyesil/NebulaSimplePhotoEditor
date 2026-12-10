using System.Windows;
using System.Windows.Interop;

namespace NebulaSimplePhotoEditor
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            AutoStart.RefreshPath();

            var window = new MainWindow();
            MainWindow = window;
            if (e.Args.Contains(AutoStart.TrayArgument))
                new WindowInteropHelper(window).EnsureHandle();   // Windows açılışı: pencere yok, yalnızca tepsi ve kısayol
            else
                window.Show();
        }
    }
}
