using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>The other program of <see cref="SingleInstanceTests"/>, each method a different one.</summary>
internal static class SingleInstanceProgram
{
    public static void Shows_itself_until_it_is_killed() => Play(only => only.Answer(new UiThread().Dispatcher, () =>
    {
        ChildProgram.Say("gosterildi");
        return true;
    }));

    public static void Never_answers() => Play(_ => { });

    private static void Play(Action<SingleInstance> begin)
    {
        begin(SingleInstance.Start(ChildProgram.Folder, out _)!);
        ChildProgram.Say("hazir");
        ChildProgram.StayUntilKilled();
    }
}
