using System;
using System.Threading;

namespace DesktopSnow;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Samo jedna instanca aplikacije.
        using var mutex = new Mutex(true, @"Local\DesktopSnow.SingleInstance", out bool isNew);
        if (!isNew) return;

        // Mora pre nego što se napravi bilo koja WinForms kontrola (tray meni).
        System.Windows.Forms.Application.EnableVisualStyles();

        var app = new System.Windows.Application
        {
            ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
        };

        using var controller = new SnowController(Settings.Load());
        app.Startup += (_, _) => controller.Start();
        app.Exit += (_, _) => controller.Dispose();
        app.Run();
    }
}
