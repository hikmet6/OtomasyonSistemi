using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

public sealed class PageLogTests
{
    private readonly ConcurrentQueue<string> lines = [];

    /// <summary>Blazor writes the text of a page's exception and the address with what was searched for; neither may stand in the program's file.</summary>
    [Fact]
    public void Blazors_own_lines_are_left_out_and_all_others_stay()
    {
        using var program = Program();
        using var pages = Pages(program);

        pages.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Components.RenderTree.Renderer").LogCritical("müşterinin adı");
        pages.GetRequiredService<ILogger<TabView>>().LogWarning("a word of our own");

        Assert.Equal(["a word of our own"], lines);
    }

    [Fact]
    public void The_programs_log_outlives_the_pages_of_one_person()
    {
        using var program = Program();
        using (var pages = Pages(program))
        {
            pages.GetRequiredService<ILogger<TabView>>().LogWarning("before");
        }

        program.CreateLogger("the next person").LogWarning("after");

        Assert.Equal(["before", "after"], lines);
    }

    /// <summary>One that came after the tabs, or is built in the services themselves, would take Blazor's lines as well.</summary>
    [Fact]
    public void Without_the_programs_log_there_are_no_tabs() =>
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddLogging(log => log.AddProvider(new LogLines(lines))).AddTabViews());

    private ILoggerFactory Program() => LoggerFactory.Create(log => log.AddProvider(new LogLines(lines)));

    private static ServiceProvider Pages(ILoggerFactory program) => new ServiceCollection().AddSingleton(program).AddTabViews().BuildServiceProvider();
}
