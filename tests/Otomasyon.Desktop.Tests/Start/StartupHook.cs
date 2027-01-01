using Otomasyon.Desktop.Tests.Start;

/// <summary>.NET calls this before the beginning of a program whose environment names this file (<see cref="ChildProgram"/>). It looks for just this name, without a namespace.</summary>
internal static class StartupHook
{
    public static void Initialize()
    {
        ChildProgram.Play();
        Environment.Exit(0);
    }
}
