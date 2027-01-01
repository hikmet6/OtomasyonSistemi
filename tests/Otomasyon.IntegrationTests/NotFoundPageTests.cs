using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Pages;

namespace Otomasyon.IntegrationTests;

/// <summary>What an unknown address shows. Pure.</summary>
public sealed class NotFoundPageTests
{
    [Fact]
    public async Task The_browser_says_it_inside_the_shell()
    {
        var html = await DrawnAsync(builder =>
        {
            builder.OpenComponent<NotFound>(0);
            builder.CloseComponent();
        });

        SaysIt(html);
        Assert.Equal(typeof(MainLayout), typeof(NotFound).GetCustomAttribute<LayoutAttribute>()!.LayoutType);
    }

    private static void SaysIt(string html)
    {
        Assert.Contains("<title>Sayfa bulunamadı</title>", html, StringComparison.Ordinal);
        Assert.Contains(">Sayfa bulunamadı</h4>", html, StringComparison.Ordinal);
        Assert.Contains(">Aradığınız sayfa mevcut değil.</p>", html, StringComparison.Ordinal);
    }

    private static async Task<string> DrawnAsync(RenderFragment body)
    {
        await using var screen = ComponentRenderer.Create();
        return await screen.HtmlAsync(await screen.ShowAsync<Document>(new() { [nameof(Document.Body)] = body }));
    }

    /// <summary>The head, where a page's title goes, and the body, as index.html has them.</summary>
    private sealed class Document : ComponentBase
    {
        [Parameter]
        public required RenderFragment Body { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.AddContent(1, Body);
        }
    }
}
