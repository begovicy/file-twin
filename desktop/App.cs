using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FileTwin.Desktop;

public static class App
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application(); app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("Theme.xaml", UriKind.Relative) });
        var window = new MainWindow();
        if (args.Length == 2 && args[0] == "--self-test")
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -12000;
            window.Top = -12000;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    await window.SelfTest(Path.GetFullPath(args[1]));
                    app.Shutdown(0);
                }
                catch (Exception ex)
                {
                    // The caller receives a nonzero exit code; details are useful for CI.
                    Console.Error.WriteLine(ex);
                    app.Shutdown(1);
                }
            };
        }
        else if (args.Length != 0) return 2;
        return app.Run(window);
    }
}
