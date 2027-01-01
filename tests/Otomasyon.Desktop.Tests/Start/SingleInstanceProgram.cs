using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>The other program of <see cref="SingleInstanceTests"/>, each explicit "test" a different one.</summary>
public sealed class SingleInstanceProgram
{
    [Fact(Explicit = true)]
    public void Shows_itself_until_it_is_killed() => Play(only =>
    {
        var ui = new UiThread();
        only.Answer(ui.Dispatcher, () =>
        {
            ChildProgram.Say("gosterildi");
            return true;
        });
    });

    [Fact(Explicit = true)]
    public void Never_answers() => Play(_ => { });

    private static void Play(Action<SingleInstance> begin)
    {
        if (ChildProgram.Folder is { } folder)
        {
            begin(SingleInstance.Start(folder)!);
            ChildProgram.Say("hazir");
            ChildProgram.StayUntilKilled();
        }
    }
}
