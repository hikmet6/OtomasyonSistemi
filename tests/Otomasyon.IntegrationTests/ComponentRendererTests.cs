using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Otomasyon.IntegrationTests;

/// <summary>The renderer the screen tests read their pages with.</summary>
public sealed class ComponentRendererTests
{
    /// <summary>A test looks for something on a page that is still drawing: it sees the page before or after a drawing, never in the middle of one.</summary>
    [Fact]
    public async Task What_is_drawn_can_be_read_while_the_page_draws_again()
    {
        await using var screen = ComponentRenderer.Create();
        await screen.ShowAsync<Page>([]);
        var page = screen.Root<Page>();
        using var enough = new CancellationTokenSource();
        var drawing = Task.Run(async () =>
        {
            while (!enough.IsCancellationRequested)
            {
                await screen.RunAsync(page.TurnAsync);
            }
        }, TestContext.Current.CancellationToken);

        try
        {
            for (var i = 0; i < 3000; i++)
            {
                Assert.Contains(screen.Parts<Part>().Count, new[] { 0, Page.Most });
                Assert.Same(page, screen.Root<Page>());
            }
        }
        finally
        {
            await enough.CancelAsync();
            await drawing;
        }
    }

    private sealed class Page : ComponentBase
    {
        public const int Most = 30;

        private bool shown;

        public Task TurnAsync()
        {
            shown = !shown;
            StateHasChanged();
            return Task.CompletedTask;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            for (var i = 0; shown && i < Most; i++)
            {
                builder.OpenComponent<Part>(0);
                builder.CloseComponent();
            }
        }
    }

    private sealed class Part : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "x");
    }
}
