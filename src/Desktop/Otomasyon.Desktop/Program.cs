using Velopack;

namespace Otomasyon.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // Before anything else: Velopack starts this program with words of its own while it installs, updates or removes it, and such a start
        // has to end here, without a window.
        Velopack().Run();

        var application = new App();
        application.InitializeComponent();
        return application.Run();
    }

    /// <summary>
    /// Velopack as this program uses it. It puts no package in place by itself at a start: it only ever knows a newer one that lies there, while the
    /// server's version counts, after a way back an older one (ADR 0035).
    /// </summary>
    internal static VelopackApp Velopack() => VelopackApp.Build().SetAutoApplyOnStartup(false);
}
