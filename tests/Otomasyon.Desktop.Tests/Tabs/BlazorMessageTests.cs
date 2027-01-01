using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>
/// The text form of Blazor's messages is not public. These talk to the real package, without a browser: when one fails after a .NET update, the form has
/// changed, and a broken tab would hang on closing or fail without a word.
/// </summary>
public sealed class BlazorMessageTests
{
    [Fact]
    public async Task A_page_that_answers_no_call_ends_when_we_answer_in_its_place()
    {
        await using var talk = new Talk();
        await talk.DrawAsync<CallsAtItsEnd>();
        Assert.Null(talk.Calls.LastOrDefault());

        var ending = talk.DisposeAsync().AsTask();
        Assert.False(ending.IsCompleted);
        talk.Answer(Assert.Single(talk.Calls.OfType<long>()));

        await ending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_exception_nobody_caught_is_heard_with_the_place_and_without_its_text()
    {
        await using var talk = new Talk();
        await talk.DrawAsync<Throws>();

        // The package says it more than once, at every step back to the page.
        var stacks = talk.Sent.Select(BlazorMessage.UnhandledIn).OfType<string>().ToList();
        Assert.NotEmpty(stacks);
        Assert.All(stacks, stack => Assert.Contains(nameof(Throws), stack, StringComparison.Ordinal));
        Assert.All(stacks, stack => Assert.DoesNotContain("müşterinin", stack, StringComparison.Ordinal));
    }

    [Fact]
    public void An_answer_names_its_call()
    {
        Assert.Equal(12, BlazorMessage.AnsweredIn(BlazorMessage.EmptyAnswer(12)));
        Assert.Null(BlazorMessage.CallIn(BlazorMessage.EmptyAnswer(12)));
        Assert.Null(BlazorMessage.UnhandledIn(BlazorMessage.EmptyAnswer(12)));
        Assert.Null(BlazorMessage.AnsweredIn("sekme-arkada:https://0.0.0.1/"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData(",")]
    [InlineData("\"on iki\",true]")]
    public void An_answer_that_breaks_off_names_none(string rest) => Assert.Null(BlazorMessage.AnsweredIn("__bwv:[\"EndInvokeJS\"," + rest));

    private sealed class CallsAtItsEnd : ComponentBase, IAsyncDisposable
    {
        [Inject]
        private IJSRuntime Scripts { get; set; } = null!;

        public async ValueTask DisposeAsync() => await Scripts.InvokeVoidAsync("deneme");
    }

    private sealed class Throws : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => throw new InvalidOperationException("müşterinin adı");
    }

    /// <summary>The package with a page that only listens.</summary>
    private sealed class Talk() : WebViewManager(
        new ServiceCollection().AddLogging().AddBlazorWebView().BuildServiceProvider(), Dispatcher.CreateDefault(), PageLink.App, new PageFiles(), new JSComponentConfigurationStore(), "index.html")
    {
        public List<string> Sent { get; } = [];

        /// <summary>What each message sent to the page is as a call: its number, or null.</summary>
        public IEnumerable<long?> Calls => Sent.Select(BlazorMessage.CallIn);

        /// <summary>The page says it is there, as Blazor's script does, and the component is drawn.</summary>
        public async Task DrawAsync<T>() where T : IComponent
        {
            await Dispatcher.InvokeAsync(() => AddRootComponentAsync(typeof(T), "#app", ParameterView.Empty));
            Receive("""__bwv:["AttachPage","https://0.0.0.1/","https://0.0.0.1/"]""");
            await Dispatcher.InvokeAsync(() => { });
            Sent.RemoveAll(message => BlazorMessage.CallIn(message) is not null);
        }

        public void Answer(long call) => Receive(BlazorMessage.EmptyAnswer(call));

        private void Receive(string message) => MessageReceived(PageLink.App, message);

        protected override void NavigateCore(Uri absoluteUri)
        {
        }

        protected override void SendMessage(string message) => Sent.Add(message);
    }
}
