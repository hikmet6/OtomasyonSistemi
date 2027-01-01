using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using Otomasyon.Desktop.Core.Tabs;

namespace Otomasyon.Desktop.Tests;

/// <summary>Both projects of the desktop app load. Nothing is shown.</summary>
public sealed class ProgramTests
{
    [Theory]
    [InlineData(typeof(MainWindow))]
    [InlineData(typeof(ITabFrame))]
    public void Every_type_of_a_project_loads(Type one) => Assert.Contains(one, one.Assembly.GetTypes());

    [Fact]
    public void Windows_lists_the_program_under_its_name()
    {
        var program = FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location);

        Assert.Equal(("Otomasyon", "Otomasyon"), (program.FileDescription, program.ProductName));
    }

    /// <summary>
    /// The installer starts the program with words of its own and waits for it to end: whatever came before would be done, or shown, in the middle of an
    /// installation. To start it here would start the real one, so the compiled method is read.
    /// </summary>
    [Fact]
    public void The_first_thing_the_program_does_is_to_ask_Velopack()
    {
        var main = typeof(Program).GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic)!;
        var code = main.GetMethodBody()!.GetILAsByteArray()!.SkipWhile(step => step == OpCodes.Nop.Value).ToArray();

        Assert.Equal((byte)OpCodes.Call.Value, code[0]);
        Assert.Equal(nameof(Program.Velopack), main.Module.ResolveMethod(BitConverter.ToInt32(code, 1))!.Name);
    }
}
