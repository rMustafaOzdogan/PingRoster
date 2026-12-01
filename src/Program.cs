using System;
using System.Reflection;
using System.Windows;

[assembly: AssemblyTitle("PingRoster")]
[assembly: AssemblyDescription("Portable Windows IP & Range Ping Utility")]
[assembly: AssemblyProduct("PingRoster")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PingRoster
{
    /// <summary>
    /// Application entry point. Initializes the WPF dispatcher on an STA thread
    /// and shows the main window built from the embedded XAML resource.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;

            try
            {
                var controller = new MainWindowController();
                app.MainWindow = controller.Window;
                app.Run(controller.Window);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "An unexpected error occurred while starting the application:\n\n" + ex.ToString(),
                    "PingRoster — Startup Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
