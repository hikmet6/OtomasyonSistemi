using System.Diagnostics;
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
}
