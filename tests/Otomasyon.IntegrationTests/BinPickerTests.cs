using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The shelf box of every form (T2-09, review I-1, M-3): from the first key of another shelf until the answer the form holds none, an
/// answer another lookup overtook says nothing, and a text that is no shelf keeps its page from saving.
/// </summary>
public sealed class BinPickerTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly BinInfo Shelf = Bin("AB01");
    private static readonly BinInfo OtherShelf = Bin("AC02");
    private const string Looking = "Raf aranıyor…";

    private static BinInfo Bin(string code) => new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, code, null, true, true);

    [Fact]
    public async Task No_shelf_is_held_while_another_is_looked_up()
    {
        await using var form = new Form();
        await form.OpenAsync();
        await form.TypeAsync("ab01");
        Assert.Equal(Shelf, form.Page.Value);
        Assert.False(form.Unread);

        var answer = form.Hold();
        var typing = form.TypeAsync("AC02");
        Assert.Null(form.Page.Value);
        Assert.True(form.Unread);
        Assert.Contains(Looking, await form.HtmlAsync(), StringComparison.Ordinal);

        answer.SetResult();
        await typing;
        Assert.Equal([Shelf, null, OtherShelf], form.Page.Told);
        Assert.False(form.Unread);
        Assert.DoesNotContain(Looking, await form.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The slower answer comes last and is another shelf's.</summary>
    [Fact]
    public async Task An_answer_a_newer_lookup_overtook_is_dropped()
    {
        await using var form = new Form();
        await form.OpenAsync();
        var slow = form.Hold();
        var first = form.TypeAsync("AB01");
        form.Answers = Task.CompletedTask;
        await form.TypeAsync("AC02");
        slow.SetResult();
        await first;

        Assert.Equal([OtherShelf], form.Page.Told);
        Assert.Equal("AC02", form.Text);
    }

    /// <summary>The page itself put a shelf there meanwhile (its suggestion), or the box is gone.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_that_comes_too_late_for_its_page_is_dropped(bool stays)
    {
        await using var form = new Form();
        await form.OpenAsync();
        var slow = form.Hold();
        var typing = form.ReadAsync("AB01");
        await (stays ? form.Page.SetAsync(OtherShelf) : form.LeaveAsync());
        slow.SetResult();
        await typing;

        Assert.Empty(form.Page.Told);
        Assert.False(form.Unread);
    }

    /// <summary>Tabbing through a box, its magnifier and the label of the same shelf read it again for its state; the form keeps it all the while.</summary>
    [Theory]
    [InlineData("AB01")]
    [InlineData(" ab01 ")]
    [InlineData("B:DEPO:AB01")]
    public async Task The_same_shelf_again_is_never_lost(string text)
    {
        await using var form = new Form { Start = Shelf };
        await form.OpenAsync();
        var slow = form.Hold();
        var typing = form.ReadAsync(text);
        Assert.Equal(Shelf, form.Page.Value);
        slow.SetResult();
        await typing;
        Assert.Empty(form.Page.Told);

        // Its count began meanwhile: that is news.
        form.Counted = true;
        await form.ReadAsync(text);
        Assert.Equal([Shelf with { CountLocked = true }], form.Page.Told);
    }

    /// <summary>A list filtered by a shelf saves nothing: it is not read without the shelf in between.</summary>
    [Fact]
    public async Task A_filter_keeps_its_shelf_until_the_other_one_is_known()
    {
        await using var form = new Form { Start = Shelf, IsFilter = true };
        await form.OpenAsync();
        await form.TypeAsync("AC02");
        await form.TypeAsync("ZZ99");
        Assert.Equal([OtherShelf, null], form.Page.Told);
    }

    [Fact]
    public async Task A_text_that_is_no_shelf_is_unread_until_it_is_mended_or_emptied()
    {
        await using var form = new Form();
        await form.OpenAsync();
        await form.TypeAsync("ZZ99");
        Assert.Contains("Raf bulunamadı.", await form.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(form.Unread);
        await form.TypeAsync(string.Empty);
        Assert.False(form.Unread);

        await form.TypeAsync("ZZ99");
        await form.TypeAsync("AB01");
        Assert.False(form.Unread);

        // Switched off, nobody can mend it and its page does not use it.
        await form.TypeAsync("ZZ99");
        await form.Page.SwitchOffAsync();
        Assert.False(form.Unread);
    }

    /// <summary>A page with one shelf box.</summary>
    private sealed class FormPage : ComponentBase
    {
        [Parameter]
        public BinInfo? Start { get; set; }

        [Parameter]
        public bool IsFilter { get; set; }

        public BinInfo? Value { get; private set; }

        /// <summary>Everything the box said.</summary>
        public List<BinInfo?> Told { get; } = [];

        private bool off;

        public Task SetAsync(BinInfo? value) => InvokeAsync(() =>
        {
            Value = value;
            StateHasChanged();
        });

        public Task SwitchOffAsync() => InvokeAsync(() =>
        {
            off = true;
            StateHasChanged();
        });

        protected override void OnInitialized() => Value = Start;

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenComponent<BinPicker>(0);
            builder.AddComponentParameter(1, nameof(BinPicker.Value), Value);
            builder.AddComponentParameter(2, nameof(BinPicker.ValueChanged), EventCallback.Factory.Create<BinInfo?>(this, value =>
            {
                Told.Add(value);
                Value = value;
            }));
            builder.AddComponentParameter(3, nameof(BinPicker.BranchId), (Guid?)Depot);
            builder.AddComponentParameter(4, nameof(BinPicker.BranchCode), "DEPO");
            builder.AddComponentParameter(5, nameof(BinPicker.IsFilter), IsFilter);
            builder.AddComponentParameter(6, nameof(BinPicker.Disabled), off);
            builder.CloseComponent();
        }
    }

    private sealed class Form : IAsyncDisposable
    {
        private readonly ComponentRenderer screen;
        private HtmlRootComponent root;

        public Form() => screen = ComponentRenderer.CreateFor([InventoryPermissions.BinsView], services =>
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, args) =>
            {
                Assert.Equal(nameof(IInventoryClient.ResolveBinAsync), name);
                var label = (string)args[0]!;
                await Answers;
                return new[] { Shelf, OtherShelf }.FirstOrDefault(b => label == "B:DEPO:" + b.Code) is { } found
                    ? ApiResult<BinInfo>.Success(found with { CountLocked = Counted })
                    : ApiResult<BinInfo>.Failed(["Raf bulunamadı."]);
            })));

        public BinInfo? Start { get; init; }

        public bool IsFilter { get; init; }

        public bool Counted { get; set; }

        /// <summary>What the lookups asked from now on wait for.</summary>
        public Task Answers { get; set; } = Task.CompletedTask;

        public FormPage Page { get; private set; } = null!;

        public bool Unread => screen.Service<UnreadNumbers>().Any(null);

        public string? Text => screen.Parts<MudBlazor.MudTextField<string>>().Single().GetState(x => x.Value);

        public TaskCompletionSource Hold()
        {
            var gate = new TaskCompletionSource();
            Answers = gate.Task;
            return gate;
        }

        public async Task OpenAsync()
        {
            root = await screen.ShowAsync<FormPage>(new() { [nameof(FormPage.Start)] = Start, [nameof(FormPage.IsFilter)] = IsFilter });
            Page = screen.Root<FormPage>();
        }

        public Task TypeAsync(string text) => screen.TypeAsync("Raf", text);

        /// <summary>The magnifier or the camera: the text is read whether it changed or not.</summary>
        public Task ReadAsync(string text) => screen.RunAsync(() => screen.Parts<BinPicker>().Single().ResolveAsync(text));

        public Task LeaveAsync() => screen.LeaveAsync<FormPage>();

        public Task<string> HtmlAsync() => screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => screen.DisposeAsync();
    }
}
