using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Pages.Putaway;
using Otomasyon.Web.Ui.Pages.Receiving;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The page of one document reads it when it opens, on a live signal and after a write: whichever answer comes last, the page
/// keeps the newest state of the document it is on (SOLID-10 E-bug-3).
/// </summary>
public sealed class DocumentAnswerScreenTests
{
    public static TheoryData<string> Pages => [nameof(OrderDetailPage), nameof(ReceiptDetailPage), nameof(PutawayDetailPage), nameof(PickListDetailPage), nameof(TransferDetailPage)];

    /// <summary>The delivery slip as well: its write, a corrected price, answers without the slip, which is then read.</summary>
    public static TheoryData<string> AllPages => [.. Pages, nameof(DeliveryNotePage)];

    /// <summary>The page stays when the address goes to another document; the first one's answer is not the second's.</summary>
    [Theory]
    [MemberData(nameof(AllPages))]
    public async Task The_late_answer_of_another_document_is_dropped(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync("ILK");
        var late = place.Hold();
        var second = place.GoAsync("IKINCI");
        await place.UntilAsync(() => place.Reads == 2);
        place.Release();
        await place.GoAsync("UCUNCU");
        await place.ShowsAsync("UCUNCU-1");

        late.SetResult();
        await second;
        await place.ShowsAsync("UCUNCU-1", not: "IKINCI");
    }

    /// <summary>A live read asked before the user's write brings the document as it was before it.</summary>
    [Theory]
    [MemberData(nameof(AllPages))]
    public async Task A_live_read_asked_before_a_write_does_not_bring_the_old_state_back(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync("ILK");
        var late = place.Hold();
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        place.Release();

        var write = await place.BeginWriteAsync();
        place.State = 2;
        place.Written(2);
        await write;
        await place.ShowsAsync("ILK-2");

        late.SetResult();
        await place.SettledAsync();
        await place.ShowsAsync("ILK-2", not: "ILK-1");
    }

    /// <summary>Someone else changed the document after the write and before its answer came: the live read that showed it knew more.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task The_answer_of_a_write_does_not_replace_a_newer_read(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync("ILK");
        var write = await place.BeginWriteAsync();
        place.State = 3;
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        await place.ShowsAsync("ILK-3");

        place.Written(2);
        await write;
        await place.ShowsAsync("ILK-3", not: "ILK-2");
    }

    /// <summary>A live read begun during a write may have seen either side of it: what the write says is shown, and the document read once more.</summary>
    [Theory]
    [MemberData(nameof(AllPages))]
    public async Task A_live_read_begun_during_a_write_neither_brings_the_old_state_back_nor_is_lost(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync("ILK");
        var write = await place.BeginWriteAsync();
        var late = place.Hold();
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        place.Release();

        place.State = 3;
        place.Written(2);
        await write;
        await place.ShowsAsync("ILK-3");
        late.SetResult();
        await place.SettledAsync();
        await place.ShowsAsync("ILK-3", not: "ILK-1");
    }

    /// <summary>
    /// The live read begun during the write saw the document before it and is answered before the read after the write, which may fail:
    /// what the write said stays.
    /// </summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task A_live_read_begun_during_a_write_does_not_come_before_the_read_after_it(string page)
    {
        foreach (var fails in new[] { false, true })
        {
            await using var place = new Place(page);
            await place.OpenAsync("ILK");
            var write = await place.BeginWriteAsync();
            var late = place.Hold();
            place.Signal();
            await place.UntilAsync(() => place.Reads == 2);

            place.State = 2;
            var again = place.Hold();
            place.Fails = fails;
            place.Written(2);
            await place.UntilAsync(() => place.Reads == 3);
            late.SetResult();
            await place.ShowsAsync("ILK-2", not: "ILK-1");

            again.SetResult();
            await write;
            await place.ShowsAsync("ILK-2", not: "ILK-1");
        }
    }

    /// <summary>A write of the document before, answered when another one is open, is not shown over it.</summary>
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task The_answer_of_a_write_stays_with_its_document(string page)
    {
        await using var place = new Place(page);
        await place.OpenAsync("ILK");
        var write = await place.BeginWriteAsync();
        await place.GoAsync("IKINCI");
        place.Written(2);
        await write;
        await place.ShowsAsync("IKINCI-1", not: "ILK");
    }

    /// <summary>
    /// A step pressed on the receipt itself, not in a window: a signal that comes while it is under way is not lost (the page read
    /// nothing while it was busy).
    /// </summary>
    [Fact]
    public async Task A_change_during_a_step_of_a_receipt_is_read()
    {
        await using var place = new Place(nameof(ReceiptDetailPage)) { Controlled = true };
        await place.OpenAsync("ILK");
        var step = place.Screen.ClickAsync("Vazgeç");
        place.State = 3;
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);

        place.Written(2);
        await step;
        await place.ShowsAsync("ILK-3", not: "ILK-2");
    }

    /// <summary>The control is asked for over the receipt the user pressed on: a change that comes behind the question makes it a conflict.</summary>
    [Fact]
    public async Task The_control_of_a_receipt_names_the_version_the_question_was_asked_over()
    {
        await using var place = new Place(nameof(ReceiptDetailPage)) { Question = new() };
        await place.OpenAsync("ILK");
        var step = place.Screen.ClickAsync("Kontrolü tamamla");
        place.State = 2;
        place.Signal();
        await place.UntilAsync(() => place.Reads == 2);
        await place.ShowsAsync("ILK-2");
        place.Question.SetResult(true);
        place.Written(3);
        await step;
        Assert.Equal("v1", place.ControlledVersion);
    }

    /// <summary>
    /// The user went to another transfer and back while the step read its own: the window opens over the transfer of the address,
    /// not over the one still on the page.
    /// </summary>
    [Fact]
    public async Task The_window_of_a_step_opens_over_the_transfer_it_was_pressed_on()
    {
        await using var place = new Place(nameof(TransferDetailPage));
        await place.OpenAsync("ILK");
        var late = place.Hold();
        var step = place.Screen.ClickAsync(TransferTexts.Cancel);
        await place.UntilAsync(() => place.Reads == 2);
        place.Release();
        await place.GoAsync("IKINCI");
        await place.ShowsAsync("IKINCI-1");
        var pending = place.Hold();
        var back = place.GoAsync("ILK");
        await place.UntilAsync(() => place.Reads == 4);

        late.SetResult();
        await place.UntilAsync(() => place.WindowTitle is not null);
        Assert.Equal($"{TransferTexts.Cancel} · ILK-1", place.WindowTitle);

        place.Written(2);
        await step;
        pending.SetResult();
        await back;
        await place.ShowsAsync("ILK-2", not: "IKINCI");
    }

    /// <summary>A read that fails is no newer state: the answer of the one before it still comes in, and the one after it as well.</summary>
    [Fact]
    public void A_failed_read_takes_no_place()
    {
        var answers = new DocumentAnswers();
        var (first, second, third) = (answers.Ask(), answers.Ask(), answers.Ask());
        Assert.True(answers.Takes(second, succeeded: false));
        Assert.True(answers.Takes(first));
        Assert.True(answers.Takes(third));
        Assert.False(answers.Takes(second, succeeded: false));
        Assert.False(answers.Takes(first));
    }

    [Fact]
    public void A_write_nothing_crossed_is_shown_and_ends_the_reads_before_it()
    {
        var answers = new DocumentAnswers();
        var (read, write) = (answers.Ask(), answers.Ask());
        Assert.True(answers.TakesWritten(write, out var readAgain));
        Assert.False(readAgain);
        Assert.False(answers.Takes(read));
        Assert.True(answers.Takes(answers.Ask()));
    }

    [Fact]
    public void A_read_begun_during_a_write_is_dropped_and_the_one_after_it_is_shown()
    {
        var answers = new DocumentAnswers();
        var (write, during) = (answers.Ask(), answers.Ask());
        Assert.True(answers.TakesWritten(write, out var readAgain));
        Assert.True(readAgain);
        var after = answers.Ask();
        Assert.False(answers.Takes(during));
        Assert.True(answers.Takes(after));
    }

    /// <summary>One of the pages: a document says its name and its state in its code, and the write is one that a window sends.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly string page;
        private readonly Dictionary<string, Guid> documents = [];
        private readonly FakeLiveTransport live = new();
        private readonly TaskCompletionSource<object> written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task answers = Task.CompletedTask;
        private HtmlRootComponent root;
        private bool opened;

        public Place(string page)
        {
            this.page = page;
            Screen = ComponentRenderer.CreateFor(
                [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsDeliver,
                 PutawayPermissions.View, PutawayPermissions.Perform, PickListPermissions.View, PickListPermissions.Execute,
                 TransferPermissions.View, TransferPermissions.Receive, DeliveryNotePermissions.View, InventoryPermissions.PriceView],
                services =>
                {
                    services.AddSingleton<ILiveTransport>(live);
                    services.AddSingleton<NavigationManager>(new TransferScreenTests.Navigation());
                    services.AddSingleton(Fake.Of<IOrdersClient>((_, args) => ReadAsync<OrderDetail>((Guid)args[0]!)));
                    services.AddSingleton(Fake.Of<IReceiptsClient>((name, args) =>
                    {
                        if (name == nameof(IReceiptsClient.GetAsync))
                        {
                            return ReadAsync<ReceiptDetail>((Guid)args[0]!);
                        }

                        ControlledVersion = (args[1] as FinishControlRequest)?.Version;
                        return StepAsync();
                    }));
                    services.AddSingleton(Fake.Of<IPutawayClient>((_, args) => ReadAsync<PutawayDetail>((Guid)args[0]!)));
                    services.AddSingleton(Fake.Of<IPickingClient>((_, args) => ReadAsync<PickListDetail>((Guid)args[0]!)));
                    services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                        ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", true, 2, 2)])
                        : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
                    services.AddSingleton(Fake.Of<IDialogService>(async (name, args) =>
                    {
                        if (name == nameof(IDialogService.ShowMessageBoxAsync))
                        {
                            return await Question!.Task;
                        }

                        opened = true;
                        WindowTitle = args[0] as string;
                        return Fake.Of<IDialogReference>(async (_, _) => DialogResult.Ok(await written.Task));
                    }));
                    services.AddSingleton(Fake.Of<ITransfersClient>((_, args) => ReadAsync<TransferDetail>((Guid)args[0]!)));
                    services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, args) => ReadAsync<DeliveryNoteDetail>((Guid)args[0]!)));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
                });
        }

        /// <summary>The receipt is controlled and goods of it wait to be given back: "Vazgeç" is a step without a window.</summary>
        public bool Controlled { get; init; }

        /// <summary>The answer to a yes or no question.</summary>
        public TaskCompletionSource<object>? Question { get; init; }

        public string? ControlledVersion { get; private set; }

        /// <summary>The title of the last window opened.</summary>
        public string? WindowTitle { get; private set; }

        private static Guid Depo { get; } = Guid.NewGuid();

        private static Guid Product { get; } = Guid.NewGuid();

        public ComponentRenderer Screen { get; }

        /// <summary>How the document stands at the server.</summary>
        public int State { get; set; } = 1;

        public int Reads { get; private set; }

        /// <summary>A read asked from now on is refused.</summary>
        public bool Fails { get; set; }

        public async Task OpenAsync(string document) => root = page switch
        {
            nameof(OrderDetailPage) => await Screen.ShowAsync<OrderDetailPage>(new() { ["Id"] = IdOf(document) }),
            nameof(ReceiptDetailPage) => await Screen.ShowAsync<ReceiptDetailPage>(new() { ["Id"] = IdOf(document) }),
            nameof(PutawayDetailPage) => await Screen.ShowAsync<PutawayDetailPage>(new() { ["Id"] = IdOf(document) }),
            nameof(TransferDetailPage) => await Screen.ShowAsync<TransferDetailPage>(new() { ["Id"] = IdOf(document) }),
            nameof(DeliveryNotePage) => await Screen.ShowAsync<DeliveryNotePage>(new() { ["Id"] = IdOf(document) }),
            _ => await Screen.ShowAsync<PickListDetailPage>(new() { ["Id"] = IdOf(document) }),
        };

        /// <summary>The address goes to another document: the router gives the same page another id.</summary>
        public Task GoAsync(string document)
        {
            var given = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = IdOf(document) });
            return Screen.RunAsync(() => page switch
            {
                nameof(OrderDetailPage) => Screen.Root<OrderDetailPage>().SetParametersAsync(given),
                nameof(ReceiptDetailPage) => Screen.Root<ReceiptDetailPage>().SetParametersAsync(given),
                nameof(PutawayDetailPage) => Screen.Root<PutawayDetailPage>().SetParametersAsync(given),
                nameof(TransferDetailPage) => Screen.Root<TransferDetailPage>().SetParametersAsync(given),
                nameof(DeliveryNotePage) => Screen.Root<DeliveryNotePage>().SetParametersAsync(given),
                _ => Screen.Root<PickListDetailPage>().SetParametersAsync(given),
            });
        }

        /// <summary>Opens the window of a write; the task it answers with ends when the write was answered and shown.</summary>
        public async Task<Task> BeginWriteAsync()
        {
            var write = Screen.ClickAsync(page switch
            {
                nameof(OrderDetailPage) or nameof(ReceiptDetailPage) => "Bilgileri düzenle",
                nameof(TransferDetailPage) => TransferTexts.Cancel,
                nameof(DeliveryNotePage) => "Fiyatı düzelt",
                _ => "Listeyi kapat",
            });
            await UntilAsync(() => opened);
            if (page == nameof(TransferDetailPage))
            {
                // Its windows open over the transfer read for them; the tests count the other reads.
                Reads--;
            }

            return write;
        }

        /// <summary>The write of <see cref="BeginWriteAsync"/>, begun at the first document, is answered with this state of it.</summary>
        public void Written(int state)
        {
            var document = Document(IdOf("ILK"), state);
            written.SetResult(document switch
            {
                OrderDetail order => new OrderOperationResult(order, null),
                TransferDetail transfer => new TransferStepDone(transfer),
                _ => document,
            });
        }

        public void Signal() => live.Send(new LiveSignal(
            page switch { nameof(ReceiptDetailPage) => LiveTopic.Receiving, nameof(TransferDetailPage) => LiveTopic.Transfers, _ => LiveTopic.Stock }, [], [], [], Wide: true));

        /// <summary>A read asked from now on is answered when the test says, with the document as it stood when it was asked.</summary>
        public TaskCompletionSource Hold()
        {
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            answers = held.Task;
            return held;
        }

        public void Release() => answers = Task.CompletedTask;

        public async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; i < 100 && !seen(); i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.True(seen(), "It did not come.");
        }

        public async Task SettledAsync()
        {
            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                await Screen.RunAsync(() => Task.CompletedTask);
            }
        }

        public async Task ShowsAsync(string code, string? not = null)
        {
            await SettledAsync();
            var html = await Screen.HtmlAsync(root);
            Assert.Contains($"{code}<", html, StringComparison.Ordinal);
            if (not is not null)
            {
                Assert.DoesNotContain(not, html, StringComparison.Ordinal);
            }
        }

        private Guid IdOf(string document) => documents.TryGetValue(document, out var id) ? id : documents[document] = Guid.NewGuid();

        private async Task<object> StepAsync() => ApiResult<ReceiptDetail>.Success((ReceiptDetail)await written.Task);

        private async Task<object> ReadAsync<T>(Guid id)
        {
            Reads++;
            var answer = Fails ? ApiResult<T>.Failed(["Okunamadı."]) : ApiResult<T>.Success((T)Document(id, State));
            await answers;
            return answer;
        }

        private object Document(Guid id, int state)
        {
            var code = $"{documents.Single(d => d.Value == id).Key}-{state}";
            return page switch
            {
                nameof(OrderDetailPage) => new OrderDetail(
                    new OrderListItem(id, code, CustomerOrderType.Order, DocumentKind.CustomerOrder, Depo, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, true, 0, null) { Version = [7] }, []),
                nameof(ReceiptDetailPage) => new ReceiptDetail(
                    id, code, Depo, "DEPO", Guid.NewGuid(), "Rulman A.Ş.", null, default, null, Controlled ? ReceiptStatus.Controlled : ReceiptStatus.AwaitingControl, "Durum", null, null, null, null, null, null, default, null,
                    $"v{state}", true, true, false, [new ReceiptLineDetail(Guid.NewGuid(), 1, Product, "RLM-1", "6205", "Adet", false, null, null, null, 5, 5, 0, "s")],
                    Controlled ? [new ReceiptDiscrepancyDetail(Guid.NewGuid(), Guid.NewGuid(), Product, "RLM-1", "6205", DiscrepancyType.Short, 1, DiscrepancyStatus.ReturnPending, null, null, null, null, null, null, "u")] : []),
                nameof(TransferDetailPage) => new TransferDetail(
                    new TransferItem(id, code, Depo, "DEPO", Guid.NewGuid(), "MGZ", TransferStatus.Preparing, null, default, "Ayşe", null, null, 0), [], null, null, null) { CanSend = true },
                nameof(DeliveryNotePage) => new DeliveryNoteDetail(
                    new DeliveryNoteItem(id, code, Depo, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", null, null, Guid.NewGuid(), null, default, "Ayşe", false, 1), "Depo", null,
                    [new DeliveryNoteLine(Product, "RLM-1", "6205", "Rulman", "SKF", 5, "Adet", null, null) { UnitPrice = 10, Currency = "TRY", CanWritePrice = true }]),
                nameof(PutawayDetailPage) => new PutawayDetail(
                    new PutawayListItem(id, code, Depo, "DEPO", DocumentRef.None, default, null, true, null, null, null, 0, 0, 0, 0, null), []),
                _ => new PickListDetail(
                    new PickListItem(id, code, Depo, "DEPO", DocumentRef.None, "MS-000001", "Çelik Makina", null, OrderPriority.Normal, default, null, true, null, null, null, 0, 0, 0, 0, null), [], true),
            };
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
