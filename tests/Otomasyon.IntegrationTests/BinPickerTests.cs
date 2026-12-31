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
/// answer another lookup overtook says nothing, and a text that is no shelf keeps its page from saving. A save pressed meanwhile waits
/// for the answer.
/// </summary>
public sealed class BinPickerTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly BinInfo Shelf = Bin("AB01");
    private static readonly BinInfo OtherShelf = Bin("AC02");
    private static readonly BinInfo Damaged = new(Guid.NewGuid(), Depot, "DEPO", BinKind.Damaged, BinAreas.DamagedCode, null, true, true);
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

    /// <summary>The box shows an area by its name, and the magnifier reads what it shows.</summary>
    [Fact]
    public async Task An_area_read_again_by_its_name_is_never_lost()
    {
        await using var form = new Form { Start = Damaged };
        await form.OpenAsync();
        Assert.Equal("Hasarlı", form.Text);
        await form.ReadAsync(form.Text!);

        Assert.Empty(form.Page.Told);
        Assert.False(form.Unread);
    }

    // A save pressed while the shelf is looked up

    /// <summary>The press goes on with the new shelf, or stops at the box when there is none; a second press adds nothing.</summary>
    [Theory]
    [InlineData("AC02", true)]
    [InlineData("ZZ99", false)]
    public async Task A_save_waits_for_the_shelf_and_then_decides(string text, bool saves)
    {
        await using var form = new Form { Start = Shelf };
        await form.OpenAsync();
        var answer = form.Hold();
        var typing = form.TypeAsync(text);
        var (press, again) = (form.SaveAsync(), form.SaveAsync());
        Assert.False(press.IsCompleted);
        Assert.Empty(form.Saved);

        answer.SetResult();
        await Task.WhenAll(typing, press, again).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        BinInfo?[] expected = saves ? [OtherShelf] : [];
        Assert.Equal(expected, form.Saved);
        Assert.Equal(!saves, (await form.HtmlAsync()).Contains("Raf bulunamadı.", StringComparison.Ordinal));

        // The next press is a press of its own.
        await form.SaveAsync();
        Assert.Equal([.. expected, .. expected], form.Saved);
    }

    /// <summary>What the page does with the shelf (it reads what lies there) belongs to the answer.</summary>
    [Fact]
    public async Task A_save_waits_until_the_page_is_done_with_the_shelf()
    {
        await using var form = new Form();
        await form.OpenAsync();
        var answer = form.Hold();
        var typing = form.TypeAsync("AC02");
        var press = form.SaveAsync();
        var work = new TaskCompletionSource();
        form.Page.Work = work.Task;
        answer.SetResult();
        await form.UntilAsync(() => form.Page.Value == OtherShelf);
        Assert.Empty(form.Saved);

        work.SetResult();
        await Task.WhenAll(typing, press);
        Assert.Equal([OtherShelf], form.Saved);
    }

    /// <summary>Another text typed meanwhile is what the press waits for, whichever answer comes first.</summary>
    [Fact]
    public async Task A_save_waits_for_the_last_text()
    {
        await using var form = new Form();
        await form.OpenAsync();
        var first = form.Hold();
        var typing = form.TypeAsync("AB01");
        var press = form.SaveAsync();
        var second = form.Hold();
        var mending = form.TypeAsync("AC02");
        first.SetResult();
        await typing;
        Assert.Empty(form.Saved);

        second.SetResult();
        await Task.WhenAll(mending, press).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal([OtherShelf], form.Saved);
    }

    /// <summary>Nothing is written from a page that was left, and the press does not wait for an answer nobody needs any more.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_save_ends_its_wait_when_the_page_is_left_or_puts_a_shelf_there(bool left)
    {
        await using var form = new Form();
        await form.OpenAsync();
        var answer = form.Hold();
        var typing = form.ReadAsync("AB01");
        var press = form.SaveAsync();
        await (left ? form.LeaveAsync() : form.Page.SetAsync(OtherShelf));
        await press.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(left ? [] : [OtherShelf], form.Saved);

        answer.SetResult();
        await typing;
        Assert.Equal(left ? 0 : 1, form.Saved.Count);
    }

    /// <summary>A box that already gave no shelf is said at once; the other shelf need not be waited for.</summary>
    [Fact]
    public async Task A_save_does_not_wait_when_another_box_stops_it_anyway()
    {
        await using var form = new Form();
        await form.OpenAsync();
        var answer = form.Hold();
        var typing = form.TypeAsync("AC02");
        form.Answers = Task.CompletedTask;
        await form.TypeAsync("ZZ99", "Hedef");
        await form.SaveAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(form.Saved);
        answer.SetResult();
        await typing;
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

    /// <summary>
    /// The page moves to another location and drops the shelf of the one before: the box says which went and holds the save, until it is
    /// emptied or another shelf is read. A box that only narrows a list has nothing to save.
    /// </summary>
    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "AB01")]
    [InlineData(true, "")]
    public async Task A_shelf_dropped_for_its_location_is_said(bool filter, string next)
    {
        var elsewhere = new BinInfo(Guid.NewGuid(), Guid.NewGuid(), "MGZ", BinKind.Shelf, "ZZ09", null, true, true);
        await using var form = new Form { Start = elsewhere, IsFilter = filter };
        await form.OpenAsync();
        await form.Page.SetAsync(null);

        Assert.Equal((!filter, filter ? string.Empty : "B:MGZ:ZZ09"), (form.Unread, form.Text ?? string.Empty));
        Assert.Equal(!filter, (await form.HtmlAsync()).Contains(BinInput.OtherLocation, StringComparison.Ordinal));
        if (!filter)
        {
            await form.TypeAsync(next);
            Assert.False(form.Unread);
            Assert.DoesNotContain(BinInput.OtherLocation, await form.HtmlAsync(), StringComparison.Ordinal);
            Assert.Equal(next.Length == 0 ? null : Shelf, form.Page.Value);
        }
    }

    /// <summary>A shelf of the same location the page itself takes out (the next form) leaves an empty box, as before.</summary>
    [Fact]
    public async Task A_shelf_of_the_same_location_goes_without_a_word()
    {
        await using var form = new Form { Start = Shelf };
        await form.OpenAsync();
        await form.Page.SetAsync(null);

        Assert.Equal((false, string.Empty), (form.Unread, form.Text ?? string.Empty));
    }

    /// <summary>A page with one shelf box, and another whose shelf it does not keep.</summary>
    private sealed class FormPage : ComponentBase
    {
        [Parameter]
        public BinInfo? Start { get; set; }

        [Parameter]
        public bool IsFilter { get; set; }

        public BinInfo? Value { get; private set; }

        /// <summary>Everything the box said.</summary>
        public List<BinInfo?> Told { get; } = [];

        /// <summary>What the page does with a shelf before it is done with it.</summary>
        public Task Work { get; set; } = Task.CompletedTask;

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
                return Work;
            }));
            builder.AddComponentParameter(3, nameof(BinPicker.BranchId), (Guid?)Depot);
            builder.AddComponentParameter(4, nameof(BinPicker.BranchCode), "DEPO");
            builder.AddComponentParameter(5, nameof(BinPicker.IsFilter), IsFilter);
            builder.AddComponentParameter(6, nameof(BinPicker.Disabled), off);
            builder.AddComponentParameter(7, nameof(BinPicker.Kinds), new[] { BinKind.Shelf, BinKind.Damaged });
            builder.CloseComponent();
            builder.OpenComponent<BinPicker>(8);
            builder.AddComponentParameter(9, nameof(BinPicker.Label), "Hedef");
            builder.AddComponentParameter(10, nameof(BinPicker.BranchCode), "DEPO");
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
                return new[] { Shelf, OtherShelf, Damaged }.FirstOrDefault(b => label == "B:DEPO:" + b.Code) is { } found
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

        public string? Text => screen.Parts<MudBlazor.MudTextField<string>>()[0].GetState(x => x.Value);

        /// <summary>The shelves the presses of "Kaydet" wrote.</summary>
        public List<BinInfo?> Saved { get; } = [];

        /// <summary>A press of "Kaydet": the page asks first, as every page does.</summary>
        public Task SaveAsync() => screen.RunAsync(async () =>
        {
            if (!await screen.Service<UnreadNumbers>().StopAsync(null))
            {
                Saved.Add(Page.Value);
            }
        });

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 200 && !done(); i++)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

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

        public Task TypeAsync(string text, string box = "Raf") => screen.TypeAsync(box, text);

        /// <summary>The magnifier or the camera: the text is read whether it changed or not.</summary>
        public Task ReadAsync(string text) => screen.RunAsync(() => screen.Parts<BinPicker>()[0].ResolveAsync(text));

        public Task LeaveAsync() => screen.LeaveAsync<FormPage>();

        public Task<string> HtmlAsync() => screen.HtmlAsync(root);

        public ValueTask DisposeAsync() => screen.DisposeAsync();
    }
}
