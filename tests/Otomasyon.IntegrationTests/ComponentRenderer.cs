#pragma warning disable BL0006 // The render tree is the only way to send an event to a drawn component without a browser.
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Services;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Draws one component without a browser and sends it the events a browser would (focus, typing), for what depends on how
/// the control library behaves and not on our own code alone. Scripts answer nothing.
/// </summary>
internal sealed class ComponentRenderer : StaticHtmlRenderer, IAsyncDisposable
{
    private readonly ServiceProvider services;
    private readonly HashSet<int> components = [];

    private ComponentRenderer(ServiceProvider services)
        : base(services, NullLoggerFactory.Instance)
    {
        this.services = services;
        ElementReferenceContext = new WebElementReferenceContext(services.GetRequiredService<IJSRuntime>());
    }

    /// <summary>A renderer with the control library's services and those the component asks for.</summary>
    public static ComponentRenderer Create(Action<IServiceCollection>? add = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddScoped<UnreadNumbers>();
        services.AddSingleton<IJSRuntime, NoScripts>();
        services.AddSingleton<NavigationManager, NoNavigation>();
        // The papers show the company's logo; there is none, a test about one gives its own client.
        services.AddScoped<CompanyBrand>();
        services.AddSingleton(Fake.Of<ICompanyClient>((_, _) => Task.FromResult<object>(ApiResult<CompanyDetails>.Success(new("Firma")))));
        add?.Invoke(services);
        return new ComponentRenderer(services.BuildServiceProvider());
    }

    /// <summary>A renderer for a whole page: the shared UI's own services and a signed-in user with these permissions; its clients are the test's.</summary>
    public static ComponentRenderer CreateFor(IEnumerable<string> permissions, Action<IServiceCollection> clients, Guid? userId = null) => Create(services =>
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [.. permissions.Select(p => new Claim(UserClaims.Permission, p)), .. userId is { } id ? [new Claim(ClaimTypes.NameIdentifier, id.ToString())] : Array.Empty<Claim>()], "test"));
        services.AddAuthorizationCore();
        services.AddOtomasyonUi();
        services.AddCascadingValue(_ => Task.FromResult(new AuthenticationState(user)));
        // No general rate was entered; a test about them gives its own client.
        services.AddSingleton(Fake.Of<IGeneralRatesClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<GeneralRateInfo>>.Success([]))));
        clients(services);
    });

    public Task<HtmlRootComponent> ShowAsync<T>(Dictionary<string, object?> parameters) where T : IComponent => Dispatcher.InvokeAsync(async () =>
    {
        var root = BeginRenderingComponent(typeof(T), ParameterView.FromDictionary(parameters));
        await root.QuiescenceTask;
        return root;
    });

    /// <summary>Begins to draw and does not wait for what the component still reads; <see cref="HtmlRootComponent.QuiescenceTask"/> ends with it.</summary>
    public Task<HtmlRootComponent> BeginAsync<T>() where T : IComponent => Dispatcher.InvokeAsync(() => BeginRenderingComponent(typeof(T), ParameterView.Empty));

    /// <summary>The drawn page itself, to give it other parameters as the router does.</summary>
    public T Root<T>() where T : IComponent => Read(() => (T)GetComponentState(IdOf<T>()).Component);

    /// <summary>The page is left: it is taken away and disposed, whatever it still waits for.</summary>
    public Task LeaveAsync<T>() where T : IComponent => RunAsync(() =>
    {
        RemoveRootComponent(IdOf<T>());
        return Task.CompletedTask;
    });

    private int IdOf<T>() => components.Single(id => GetComponentState(id).Component is T);

    public Task<string> HtmlAsync(HtmlRootComponent root) => Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));

    public T Service<T>() where T : notnull => services.GetRequiredService<T>();

    /// <summary>Runs on the renderer's own thread, as every call into a drawn component must.</summary>
    public Task RunAsync(Func<Task> work) => Dispatcher.InvokeAsync(work);

    /// <summary>
    /// What a test reads of the drawn page is read on the renderer's own thread too, between two drawings: read beside one, a component
    /// is still listed that the renderer has taken away, or the list changes while it is gone through. From that thread it reads at once.
    /// </summary>
    private T Read<T>(Func<T> read) => Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

    /// <summary>Sends an event to every input box that listens for it.</summary>
    public Task SendAsync(string name, EventArgs args) => Dispatcher.InvokeAsync(async () =>
    {
        foreach (var handler in Handlers(name).ToList())
        {
            await DispatchEventAsync(handler, null, args);
        }
    });

    /// <summary>The browser says of the one picture that listens for it that it was drawn (<c>onload</c>) or could not be (<c>onerror</c>).</summary>
    public Task PictureAsync(string name) => Dispatcher.InvokeAsync(() => DispatchEventAsync(
        components.SelectMany(Frames).Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == name && f.AttributeEventHandlerId != 0).AttributeEventHandlerId,
        null, name == "onerror" ? new Microsoft.AspNetCore.Components.Web.ErrorEventArgs() : new ProgressEventArgs()));

    /// <summary>The drawn components of one type in the order they were drawn: a test raises what the user would (a customer chosen, a tab opened).</summary>
    public IReadOnlyList<T> Parts<T>() where T : IComponent => Read(() =>
    {
        var found = new List<T>();
        foreach (var id in components.Order())
        {
            var frames = GetCurrentRenderTreeFrames(id);
            for (var i = 0; i < frames.Count; i++)
            {
                if (frames.Array[i] is { FrameType: RenderTreeFrameType.Component, Component: T part })
                {
                    found.Add(part);
                }
            }
        }

        return found;
    });

    /// <summary>The first button that says exactly <paramref name="text"/>, or the last (a form above a list has the first).</summary>
    public MudButton Button(string text, bool first = true)
    {
        var said = Buttons(text);
        return said.Count == 0 ? throw new InvalidOperationException($"No button says \"{text}\".") : first ? said[0] : said[^1];
    }

    /// <summary>Every button that says exactly <paramref name="text"/>, in the order they were drawn.</summary>
    public IReadOnlyList<MudButton> Buttons(string text) =>
        Read(() => Parts<MudButton>().Where(b => TextOf(b.ChildContent).Trim() == text).ToList());

    /// <summary>Whether a tap on this part stays with it: an element around it, in the same markup, keeps clicks from the row that opens on one.</summary>
    public bool KeepsItsTaps(IComponent part) => Read(() => components.Any(id =>
    {
        var frames = Frames(id);
        return Enumerable.Range(0, frames.Count).Any(i => frames[i].FrameType == RenderTreeFrameType.Element
            && frames.Skip(i).Take(frames[i].ElementSubtreeLength).Any(f => f.FrameType == RenderTreeFrameType.Component && ReferenceEquals(f.Component, part))
            && frames.Skip(i + 1).TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute)
                .Any(f => f.AttributeName == "__internal_stopPropagation_onclick" && f.AttributeValue is true));
    }));

    /// <summary>Whether every link to <paramref name="address"/>, one at least, keeps its own click from the row around it.</summary>
    public bool LinksKeepTheirTaps(string address) => Read(() =>
    {
        var links = components.SelectMany(id =>
        {
            var frames = Frames(id);
            return Enumerable.Range(0, frames.Count).Where(i => frames[i] is { FrameType: RenderTreeFrameType.Element, ElementName: "a" })
                .Select(i => frames.Skip(i + 1).TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute).ToList());
        }).Where(link => link.Any(a => a.AttributeName == "href" && a.AttributeValue as string == address)).ToList();
        return links.Count > 0 && links.All(link => link.Any(a => a.AttributeName == "__internal_stopPropagation_onclick" && a.AttributeValue is true));
    });

    /// <summary>Follows the one link to <paramref name="address"/> as far as the page hears of it: the browser itself goes there.</summary>
    public Task FollowAsync(string address) => Dispatcher.InvokeAsync(() =>
    {
        var handler = components.SelectMany(id =>
        {
            var frames = Frames(id);
            return Enumerable.Range(0, frames.Count).Where(i => frames[i] is { FrameType: RenderTreeFrameType.Element, ElementName: "a" })
                .Select(i => frames.Skip(i + 1).TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute).ToList());
        }).Single(link => link.Any(a => a.AttributeName == "href" && a.AttributeValue as string == address))
            .Single(a => a.AttributeName == "onclick").AttributeEventHandlerId;
        return DispatchEventAsync(handler, null, new MouseEventArgs { Type = "click" });
    });

    /// <summary>Presses the nth button of plain HTML, none of the control library, that is labelled so or else says so. One that is not enabled fails the test.</summary>
    public Task PressAsync(string name, int nth = 0) => Dispatcher.InvokeAsync(() =>
    {
        var button = components.SelectMany(id =>
        {
            var frames = Frames(id);
            return Enumerable.Range(0, frames.Count).Where(i => frames[i] is { FrameType: RenderTreeFrameType.Element, ElementName: "button" })
                .Select(i => frames.GetRange(i + 1, frames[i].ElementSubtreeLength - 1));
        }).Where(inner => (Attribute(inner, "aria-label") ?? string.Concat(inner.Where(f => f.FrameType == RenderTreeFrameType.Text).Select(f => f.TextContent)).Trim()) as string == name)
            .ElementAtOrDefault(nth) ?? throw new InvalidOperationException($"No button says \"{name}\".");
        return Attribute(button, "disabled") is true
            ? throw new InvalidOperationException($"The button \"{name}\" is disabled.")
            : DispatchEventAsync(button.First(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "onclick").AttributeEventHandlerId, null, new MouseEventArgs());
    });

    private static object? Attribute(IEnumerable<RenderTreeFrame> element, string name) =>
        element.TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute).FirstOrDefault(f => f.AttributeName == name).AttributeValue;

    /// <summary>Taps the one row (a paper the page listens to) that names <paramref name="text"/>.</summary>
    public Task TapAsync(string text)
    {
        var row = Read(() => Parts<MudPaper>().Single(p => p.UserAttributes.ContainsKey("onclick") && TextOf(p.ChildContent).Contains(text, StringComparison.Ordinal)));
        return RunAsync(() => ((EventCallback<MouseEventArgs>)row.UserAttributes["onclick"]!).InvokeAsync(new MouseEventArgs()));
    }

    /// <summary>Taps the one item of a list that says exactly <paramref name="text"/>: the list marks it as in a browser, before the page hears of it.</summary>
    public Task TapItemAsync<T>(string text) => Dispatcher.InvokeAsync(() =>
    {
        var item = components.SelectMany(Frames).Single(f => f is { FrameType: RenderTreeFrameType.Component, Component: MudListItem<T> part } && part.Text == text);
        return DispatchEventAsync(ClickHandler(item.ComponentId) ?? throw new InvalidOperationException($"\"{text}\" does not hear a tap."), null, new MouseEventArgs());
    });

    /// <summary>Presses a button as the user can: one that is not enabled fails the test.</summary>
    public Task ClickAsync(string text, bool first = true)
    {
        var button = Button(text, first);
        return button.Disabled
            ? throw new InvalidOperationException($"The button \"{text}\" is disabled.")
            : RunAsync(() => button.OnClick.InvokeAsync(new MouseEventArgs()));
    }

    /// <summary>
    /// Types into the box a label names and leaves it, through the events of its input element. A test about what a page does
    /// with a typed value goes this way: a value set in the page's own row object would not show that the page was never told
    /// (T2-04, B-9).
    /// </summary>
    public Task TypeAsync(string label, string text, int nth = 0) => Dispatcher.InvokeAsync(async () =>
    {
        foreach (var (name, args) in new (string, EventArgs)[]
            { ("onfocus", new FocusEventArgs()), ("oninput", new ChangeEventArgs { Value = text }), ("onchange", new ChangeEventArgs { Value = text }), ("onblur", new FocusEventArgs()) })
        {
            // Each event draws again, and a new drawing may have new handlers.
            if (InputHandler(BoxId(label, nth), name) is { } handler)
            {
                await DispatchEventAsync(handler, null, args);
            }
        }
    });

    /// <summary>One key in the box a label names: its new text, while the user is still in it.</summary>
    public Task KeyAsync(string label, string text, int nth = 0) => RaiseAsync(label, "oninput", new ChangeEventArgs { Value = text }, nth);

    /// <summary>The user goes on from the box a label names.</summary>
    public Task LeaveBoxAsync(string label) => RaiseAsync(label, "onblur", new FocusEventArgs());

    private Task RaiseAsync(string label, string name, EventArgs args, int nth = 0) => Dispatcher.InvokeAsync(() =>
        DispatchEventAsync(InputHandler(BoxId(label, nth), name) ?? throw new InvalidOperationException($"\"{label}\" does not hear {name}."), null, args));

    /// <summary>The nth number or text box whose label begins with <paramref name="label"/>.</summary>
    private int BoxId(string label, int nth) => components.Order()
        .SelectMany(id => Frames(id))
        .Where(f => f is { FrameType: RenderTreeFrameType.Component, Component: { } part }
            && (part is NumberBox ? typeof(MudNumericField<decimal?>) : part.GetType()) is { IsGenericType: true } type
            && (type.GetGenericTypeDefinition() == typeof(MudNumericField<>) || type.GetGenericTypeDefinition() == typeof(MudTextField<>))
            && type.GetProperty("Label")!.GetValue(part) is string said && said.StartsWith(label, StringComparison.Ordinal))
        .Select(f => (int?)f.ComponentId).ElementAtOrDefault(nth) ?? throw new InvalidOperationException($"No box says \"{label}\".");

    private ulong? ClickHandler(int component) => Frames(component)
        .Select(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "onclick" && f.AttributeEventHandlerId != 0 ? f.AttributeEventHandlerId
            : f.FrameType == RenderTreeFrameType.Component ? ClickHandler(f.ComponentId) : null)
        .FirstOrDefault(handler => handler is not null);

    private ulong? InputHandler(int component, string name)
    {
        string? element = null;
        foreach (var frame in Frames(component))
        {
            if (frame.FrameType == RenderTreeFrameType.Element)
            {
                element = frame.ElementName;
            }
            else if (element is "input" or "textarea" && frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == name && frame.AttributeEventHandlerId != 0)
            {
                return frame.AttributeEventHandlerId;
            }
            else if (frame.FrameType == RenderTreeFrameType.Component && InputHandler(frame.ComponentId, name) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }

    private List<RenderTreeFrame> Frames(int component)
    {
        var frames = GetCurrentRenderTreeFrames(component);
        return [.. frames.Array.Take(frames.Count)];
    }

    private static string TextOf(RenderFragment? content)
    {
        if (content is null)
        {
            return string.Empty;
        }

        using var tree = new RenderTreeBuilder();
        content(tree);
        var frames = tree.GetFrames();
        return string.Concat(frames.Array.Take(frames.Count).Select(f => f.FrameType switch
        {
            RenderTreeFrameType.Text => f.TextContent,
            RenderTreeFrameType.Markup => f.MarkupContent,
            RenderTreeFrameType.Attribute when f.AttributeValue is RenderFragment inner => TextOf(inner),
            _ => string.Empty,
        }));
    }

    private IEnumerable<ulong> Handlers(string name)
    {
        foreach (var id in components.Order().ToList())
        {
            var frames = GetCurrentRenderTreeFrames(id);
            string? element = null;
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType == RenderTreeFrameType.Element)
                {
                    element = frame.ElementName;
                }
                else if (element == "input" && frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == name && frame.AttributeEventHandlerId != 0)
                {
                    yield return frame.AttributeEventHandlerId;
                }
            }
        }
    }

    // Which components are drawn, to find their event handlers.
    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
    {
        for (var i = 0; i < renderBatch.UpdatedComponents.Count; i++)
        {
            components.Add(renderBatch.UpdatedComponents.Array[i].ComponentId);
        }

        for (var i = 0; i < renderBatch.DisposedComponentIDs.Count; i++)
        {
            components.Remove(renderBatch.DisposedComponentIDs.Array[i]);
        }

        return Task.CompletedTask;
    }

    protected override void HandleException(Exception exception) => throw new InvalidOperationException("The component failed.", exception);

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await services.DisposeAsync();
    }

    private sealed class NoScripts : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult<TValue>(default!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult<TValue>(default!);
    }

    private sealed class NoNavigation : NavigationManager
    {
        public NoNavigation() => Initialize("https://localhost/", "https://localhost/");

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
