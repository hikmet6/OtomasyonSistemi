using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>Where a press on a link of a page leads: on in the page, to another tab, to the computer's own programs, or nowhere.</summary>
[Collection(TabStage.Collection)]
public sealed class TabViewLinkTests
{
    private const int Ctrl = 2;
    private const int Shift = 8;

    [Fact(Explicit = true)]
    public Task A_link_goes_where_the_person_asked() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        var opened = new List<TabLink>();
        view.OpenRequested += opened.Add;
        var left = new List<string>();
        TabStage.Web(view).SourceChanged += (_, _) => left.Add(TabStage.Web(view).Source);

        async Task Press(string href, string button = "left", int modifiers = 0, string target = "")
        {
            // Above everything else of the page, so the press meets it.
            await TabStage.JsAsync(view, $$"""
                document.querySelector('#deneme')?.remove();
                document.body.insertAdjacentHTML('beforeend', `<a id="deneme" href="{{href}}" target="{{target}}" style="position:fixed;top:0;left:0;z-index:99999;background:white">deneme <b>et</b></a>`);
                """);
            await TabStage.PressAsync(view, "#deneme b", button, modifiers);
        }

        async Task Opens(TabLink link)
        {
            await TabStage.UntilAsync(() => opened.Count > 0, link.ToString());
            Assert.Equal(link, Assert.Single(opened));
            opened.Clear();
        }

        // In the app.
        await Press("/gorevler?durum=a%20b#alt", target: "_blank");
        await Opens(new("/gorevler?durum=a%20b", Behind: false));
        await Press("/gorevler", modifiers: Shift);
        await Opens(new("/gorevler", Behind: false));
        await Press("/gorevler", modifiers: Ctrl);
        await Opens(new("/gorevler", Behind: true));
        await Press("gorevler", button: "middle");
        await Opens(new("/gorevler", Behind: true));
        await Press("/gorevler", target: "_blank", modifiers: Ctrl);
        await Opens(new("/gorevler", Behind: true));
        await TabStage.JsAsync(view, "void window.open('/gorevler?a=1')");
        await Opens(new("/gorevler?a=1", Behind: false));
        Assert.Equal(["attach"], frame.Heard);

        // Outside it.
        foreach (var address in new[] { "https://example.com/a?b=c", "http://example.com/", "mailto:deneme@example.com?subject=a%20b", "tel:+902120000000" })
        {
            await Press(address);
            await TabStage.UntilAsync(() => stage.Outside.Count > 0, address);
            Assert.Equal(address, Assert.Single(stage.Outside));
            stage.Outside.Clear();
        }

        await Press("https://example.com/", target: "_blank");
        await Press("https://example.com/", modifiers: Ctrl);
        await TabStage.UntilAsync(() => stage.Outside.Count == 2, "foreign pages in another window");
        stage.Outside.Clear();

        // Nowhere.
        foreach (var address in new[] { "file:///C:/Windows/win.ini", "C:/Windows/win.ini", "javascript:window.denendi=1", "ms-settings:about", "blob:https://0.0.0.1/0e8a" })
        {
            await Press(address);
            await Press(address, target: "_blank");
            await Press(address, modifiers: Ctrl);
        }

        await TabStage.JsAsync(view, "void [window.open(''), window.open('about:blank'), window.open(URL.createObjectURL(new Blob(['a']))), window.open('file:///C:/Windows/win.ini')]");
        await Task.Delay(500);
        Assert.Empty(opened);
        Assert.Empty(stage.Outside);
        Assert.Equal("null", await TabStage.JsAsync(view, "window.denendi"));
        Assert.Equal(["attach"], frame.Heard);
        Assert.Empty(left);

        // On in the page.
        await Press("/gorevler?durum=a%20b");
        await TabStage.UntilAsync(() => frame.Heard.Contains("went /gorevler?durum=a%20b"), "the other screen");
        Assert.Equal(["attach", "follow /gorevler?durum=a%20b", "went /gorevler?durum=a%20b"], frame.Heard);
        Assert.Empty(opened);
        Assert.Single(frame.Loads);
        Assert.Null(view.Problem);
    });

    [Fact(Explicit = true)]
    public Task A_page_cannot_close_the_program() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());
        var window = Window.GetWindow(view)!;
        var asked = 0;
        void Stay(object? sender, CancelEventArgs closing)
        {
            asked++;
            closing.Cancel = true;
        }

        window.Closing += Stay;
        await TabStage.JsAsync(view, "window.close()");
        await Task.Delay(500);
        window.Closing -= Stay;

        Assert.Equal(0, asked);
    });

    /// <summary>Move says no to it, and the browser goes there all the same.</summary>
    [Fact(Explicit = true)]
    public Task A_page_of_the_browsers_own_is_not_taken_for_ours() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);

        await TabStage.JsAsync(view, "location.href = 'about:srcdoc'");
        await TabStage.UntilAsync(() => view.Problem is not null, "a word about the page that is gone");

        Assert.Equal(TabProblem.ProcessEnded, view.Problem);
        await view.ReloadAsync();
        await stage.DrawnAsync(view, frame, load: 2);
        Assert.Null(view.Problem);
    });

    /// <summary>Only a press of the person starts another program, also one that goes through the code of a page first.</summary>
    [Fact(Explicit = true)]
    public Task A_page_starts_no_other_program_by_itself() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());

        // For the browser a script of TabStage.JsAsync is a press of the person, and for some seconds after it every other one too.
        Task<string> ByItself(string script) =>
            TabStage.Web(view).CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script }));
        await TabStage.UntilAsync(async () => (await ByItself("navigator.userActivation.isActive")).Contains("false", StringComparison.Ordinal), "the end of the press");

        await ByItself("void window.open('https://example.com/')");
        await ByItself("location.href = 'mailto:deneme@example.com'");
        await ByItself("Blazor.navigateTo('tel:+902120000000')");
        await Task.Delay(500);
        Assert.Empty(stage.Outside);

        await TabStage.JsAsync(view, """
            document.body.insertAdjacentHTML('beforeend', '<button id="deneme" style="position:fixed;top:0;left:0;z-index:99999">deneme</button>');
            document.querySelector('#deneme').onclick = () => setTimeout(() => Blazor.navigateTo('https://example.com/'), 50);
            """);
        await TabStage.PressAsync(view, "#deneme");
        await TabStage.UntilAsync(() => stage.Outside.Count > 0, "the page outside");
        Assert.Equal("https://example.com/", Assert.Single(stage.Outside));
    });

    /// <summary>The tab may say no: the pinned Ana Sayfa opens everything elsewhere.</summary>
    [Fact(Explicit = true)]
    public Task The_page_stays_where_the_tab_says_no() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame("/") { OnFollow = _ => false };
        var view = await stage.OpenDrawnAsync(frame);

        await TabStage.JsAsync(view, "Blazor.navigateTo('/gorevler')");
        await TabStage.JsAsync(view, "Blazor.navigateTo('/boyle-bir-sayfa-yok')");
        await TabStage.UntilAsync(() => frame.Heard.Count(line => line.StartsWith("follow", StringComparison.Ordinal)) == 2, "both questions");

        Assert.Equal(["attach", "follow /gorevler", "follow /boyle-bir-sayfa-yok"], frame.Heard);
        Assert.Equal("\"/\"", await TabStage.JsAsync(view, "location.pathname"));
    });

    /// <summary>The router loads the whole page for a link it does not know, and the page's own button after a failure does too. The tab makes a new page then.</summary>
    [Fact(Explicit = true)]
    public Task A_page_that_loads_itself_again_is_a_new_one() => TabStage.RunAsync(async stage =>
    {
        var frame = new StageFrame();
        var view = await stage.OpenDrawnAsync(frame);
        var first = TabStage.Web(view);

        await TabStage.JsAsync(view, "document.body.insertAdjacentHTML('beforeend', '<a id=\"deneme\" href=\"/boyle-bir-sayfa-yok?a=1\">deneme</a>'); document.querySelector('#deneme').click()");
        await stage.DrawnAsync(view, frame, load: 2);

        Assert.True(frame.Loads[0].Disposed);
        Assert.False(frame.Loads[1].Disposed);
        // The old page says where it went, and only then is it not asked any more.
        Assert.Equal(["went /boyle-bir-sayfa-yok?a=1", "starts anew", "attach"], frame.Heard[^3..]);
        Assert.Single(frame.Heard, "starts anew");
        Assert.Equal("/boyle-bir-sayfa-yok?a=1", frame.Address);
        Assert.Contains("Sayfa bulunamadı", await TabStage.JsAsync(view, "document.body.innerText"), StringComparison.Ordinal);

        // With changes nobody saved the browser would ask first, in its own words.
        await TabStage.JsAsync(view, "addEventListener('beforeunload', event => event.preventDefault())");
        await TabStage.PressAsync(view, "body");
        await TabStage.JsAsync(view, "location.reload()");
        await stage.DrawnAsync(view, frame, load: 3);

        Assert.Equal("/boyle-bir-sayfa-yok?a=1", frame.Address);
        Assert.Null(view.Problem);
        Assert.Empty(stage.Log);
    });
}
