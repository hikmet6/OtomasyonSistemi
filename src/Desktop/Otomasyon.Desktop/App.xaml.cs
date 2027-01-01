using System.Globalization;
using System.Windows;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop;

/// <summary>
/// What WPF says of the life of the program, handed on to <see cref="DesktopProgram"/>. Not to be made in a test: WPF starts the program, with its window and its
/// real data folder, as soon as there is one of these and the thread has time, also when nobody calls Run.
/// </summary>
public partial class App : Application
{
    private DesktopProgram? program;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Numbers and dates as the web shows them, also on a computer whose Windows speaks another language.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("tr-TR");
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture;

        program = new DesktopProgram(new Surroundings { Arguments = e.Args, PackagedServer = PackagedServer.Address, End = Shutdown });
        program.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        program?.EndNow();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        program?.Dispose();
        base.OnExit(e);
    }
}
