using System.Text.Json;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>What the browser makes of our style sheet where MudBlazor's has its say too, on the parts as MudBlazor writes them.</summary>
[Collection(TabStage.Collection)]
public sealed class PageLookTests
{
    private const string Accent = "rgb(31, 111, 178)";

    /// <summary>Who works with the keyboard alone has to see where they are. The mark of a part may not stand on its own colour.</summary>
    [Fact(Explicit = true)]
    public Task The_part_with_the_keyboard_is_marked_where_it_can_be_seen() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame("/gorevler"));
        await PutAsync(view, """
            <button id="dolu" class="mud-button-root mud-button mud-button-filled mud-button-filled-primary">Kaydet</button>
            <button id="bos" class="mud-button-root mud-button mud-button-outlined">Vazgeç</button>
            <label class="mud-checkbox"><span id="kutu" class="mud-button-root mud-icon-button mud-checkbox-button"><input type="checkbox" class="mud-checkbox-input"></span></label>
            <label class="mud-radio"><span id="yuvarlak" class="mud-button-root mud-icon-button mud-radio-button"><input type="radio" class="mud-radio-input"></span></label>
            <label class="mud-switch"><span id="anahtar" class="mud-button-root mud-icon-button mud-switch-base"><span class="mud-switch-button"><input type="checkbox" class="mud-switch-input"></span></span></label>
            <div class="mud-snackbar mud-alert-filled-success"><button id="kapat" class="mud-button-root mud-icon-button">x</button></div>
            <div class="page-failed"><button id="yeniden">Sayfayı yeniden aç</button></div>
            """);
        // The page believes that it has the keyboard, and the person keeps theirs. Without a mouse a browser takes what code does there for the keyboard's.
        await TabStage.CommandAsync(view, "Emulation.setFocusEmulationEnabled", new { enabled = true });
        await TabStage.UntilAsync(async () => await TabStage.JsAsync(view, "document.hasFocus()") == "true", "the page with the keyboard");

        Dictionary<string, string> marks = [];
        foreach (var id in new[] { "dolu", "bos", "kutu", "yuvarlak", "anahtar", "kapat", "yeniden" })
        {
            marks[id] = JsonSerializer.Deserialize<string>(await TabStage.JsAsync(view, $$"""
                (() => { const part = document.getElementById('{{id}}'), look = getComputedStyle(part);
                    (part.querySelector('input') ?? part).focus();
                    return [look.outlineStyle, look.outlineWidth, look.outlineColor, look.outlineOffset].join(' '); })()
                """))!;
        }

        Assert.Equal(
            new()
            {
                ["dolu"] = $"solid 2px {Accent} 2px",
                ["bos"] = $"solid 2px {Accent} -2px",
                ["kutu"] = $"solid 2px {Accent} -2px",
                ["yuvarlak"] = $"solid 2px {Accent} -2px",
                ["anahtar"] = $"solid 2px {Accent} -2px",
                ["kapat"] = "solid 2px rgb(255, 255, 255) -2px",
                ["yeniden"] = $"solid 2px {Accent} 2px",
            },
            marks);
    });

    /// <summary>In the theme's shade it was 1.08:1 on white.</summary>
    [Fact(Explicit = true)]
    public Task The_row_that_Enter_opens_is_marked_in_the_list_of_the_search() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame("/gorevler"));
        await PutAsync(view, """<div class="mud-list-item mud-list-item-clickable global-search-active" id="satir">6204 2RS</div>""");

        Assert.Equal(
            $"\"{Accent} 3px 0px 0px 0px inset\"",
            await TabStage.JsAsync(view, "getComputedStyle(document.getElementById('satir')).boxShadow"));
        Assert.DoesNotContain("rgba", await TabStage.JsAsync(view, "getComputedStyle(document.getElementById('satir')).backgroundColor"), StringComparison.Ordinal);
    });

    /// <summary>In the place of the page, whose own parts would be between them.</summary>
    private static Task PutAsync(Otomasyon.Desktop.Tabs.TabView view, string html) =>
        TabStage.JsAsync(view, $"document.body.innerHTML = {JsonSerializer.Serialize(html)}");
}
