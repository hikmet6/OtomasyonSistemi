using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Pages.Parties;
using Otomasyon.Web.Ui.Parties;
using CustomerSide = Otomasyon.Web.Ui.Pages.Parties.PartyFormDialog.CustomerSide;

namespace Otomasyon.IntegrationTests;

/// <summary>"Aday müşteri" on the screens (CRM-02): the party window, the Cariler list and the company card.</summary>
public sealed class PartyCandidateScreenTests
{
    private const string Convert = "Müşteriye çevir";
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly byte[] Opened = [1, 2, 3, 4, 5, 6, 7, 8];

    /// <summary>A save that touches something else sends the state it opened.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Saving_the_window_keeps_the_state(bool customer, bool candidate)
    {
        await using var place = new Place(customer, candidate);
        await place.OpenWindowAsync(place.Card);
        await place.Screen.TypeAsync("Telefon", "0216 1");
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Saved);
        Assert.Equal((customer, candidate, true, "0216 1"), (sent.IsCustomer, sent.IsCandidate, sent.IsSupplier, sent.Phone));
        Assert.Equal(Opened, sent.RowVersion);
    }

    [Theory]
    [InlineData(CustomerSide.Customer, true, false)]
    [InlineData(CustomerSide.Candidate, false, true)]
    [InlineData(CustomerSide.None, false, false)]
    public async Task The_window_offers_three_states(CustomerSide chosen, bool customer, bool candidate)
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.OpenWindowAsync(place.Card);
        Assert.Equal(CustomerSide.Candidate, Side(place).Value);

        await place.Screen.RunAsync(() => Side(place).ValueChanged.InvokeAsync(chosen));
        await place.Screen.ClickAsync("Kaydet");

        var sent = Assert.Single(place.Saved);
        Assert.Equal((customer, candidate), (sent.IsCustomer, sent.IsCandidate));
    }

    [Fact]
    public async Task A_new_card_starts_as_a_customer_and_whoever_was_one_cannot_choose_to_be_a_candidate()
    {
        await using var place = new Place(customer: false, candidate: false, was: true);
        await place.OpenWindowAsync(null);
        Assert.Equal((CustomerSide.Customer, false), (Side(place).Value, CandidateChoice(place).Disabled));
        Assert.False(Explained());

        await place.Screen.ClickAsync("Vazgeç");
        await place.OpenWindowAsync(place.Card);
        Assert.Equal((CustomerSide.None, true, true), (Side(place).Value, CandidateChoice(place).Disabled, Explained()));

        bool Explained() => place.Screen.Parts<MudText>().Any(t => t.Typo == Typo.caption);
    }

    /// <summary>After a lost answer the same form goes again under its key and finds its card; a changed one is another card. An edit has its version instead.</summary>
    [Fact]
    public async Task A_new_card_whose_answer_was_lost_goes_again_with_the_same_key()
    {
        await using var place = new Place(customer: true, candidate: false) { Created = () => Task.FromResult(Lost) };
        await place.OpenWindowAsync(null);
        await place.Screen.TypeAsync("Unvan", "Çelik Rulman");
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.ClickAsync("Kaydet");
        await place.Screen.TypeAsync("Telefon", "0216 1");
        await place.Screen.ClickAsync("Kaydet");

        var keys = place.Saved.Select(r => r.IdempotencyKey).ToList();
        Assert.Equal(3, keys.Count);
        Assert.Matches("^[0-9a-f]{32}$", keys[0]);
        Assert.Equal(keys[0], keys[1]);
        Assert.NotEqual(keys[1], keys[2]);

        await place.Screen.ClickAsync("Vazgeç");
        await place.OpenWindowAsync(place.Card);
        await place.Screen.ClickAsync("Kaydet");
        Assert.Null(place.Saved[^1].IdempotencyKey);
    }

    [Fact]
    public async Task A_double_click_sends_a_new_card_once()
    {
        var answer = new TaskCompletionSource<ApiResult<PartySummary>>();
        await using var place = new Place(customer: true, candidate: false) { Created = () => answer.Task };
        await place.OpenWindowAsync(null);
        await place.Screen.TypeAsync("Unvan", "Çelik Rulman");

        var save = place.Screen.Button("Kaydet");
        Task first = Task.CompletedTask, second = Task.CompletedTask;
        await place.Screen.RunAsync(() =>
        {
            (first, second) = (save.OnClick.InvokeAsync(new()), save.OnClick.InvokeAsync(new()));
            return Task.CompletedTask;
        });
        answer.SetResult(ApiResult<PartySummary>.Success(place.Card));
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Single(place.Saved);
    }

    private static ApiResult<PartySummary> Lost => ApiResult<PartySummary>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true });

    /// <summary>The list ignores a text that is too short, and so does its file; the API would refuse it.</summary>
    [Fact]
    public async Task The_export_leaves_out_a_text_the_list_does_not_search()
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.ShowAsync<PartiesPage>([]);
        await place.Screen.TypeAsync("Ara", "çe");
        await place.Screen.RunAsync(() => place.Screen.Parts<FacetChips<string>>().Single().SelectedChanged.InvokeAsync(PartyRoles.Candidate));

        Assert.Equal((null, "candidate"), place.Listed[^1]);
        Assert.Equal("role=candidate", place.Screen.Parts<ExcelExportButton>().Single().Query!()?.TrimStart('?'));
    }

    /// <summary>A text shortened below what is searched leaves the list as it was read, and the file is the list.</summary>
    [Fact]
    public async Task The_export_is_made_for_the_text_the_list_was_read_with()
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.ShowAsync<PartiesPage>([]);
        await place.Screen.TypeAsync("Ara", "çelik");
        await place.Screen.TypeAsync("Ara", "çe");

        Assert.Equal("çelik", place.Listed[^1].Query);
        Assert.Equal("q=%C3%A7elik", place.Screen.Parts<ExcelExportButton>().Single().Query!()?.TrimStart('?'));
    }

    [Fact]
    public async Task The_list_filters_by_role_with_the_search_and_the_export()
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.ShowAsync<PartiesPage>([]);
        await ChooseAsync(PartyRoles.Candidate);
        await place.Screen.TypeAsync("Ara", "çelik");
        await ChooseAsync(PartyRoles.Supplier);
        await ChooseAsync("");

        Assert.Equal([(null, null), (null, "candidate"), ("çelik", "candidate"), ("çelik", "supplier"), ("çelik", null)], place.Listed);
        await ChooseAsync(PartyRoles.Candidate);
        Assert.Equal("q=%C3%A7elik&role=candidate", place.Screen.Parts<Otomasyon.Web.Ui.Excel.ExcelExportButton>().Single().Query!()?.TrimStart('?'));

        Task ChooseAsync(string role) => place.Screen.RunAsync(() => place.Screen.Parts<FacetChips<string>>().Single().SelectedChanged.InvokeAsync(role));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_list_asks_before_it_makes_a_customer(bool sure)
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.ShowAsync<PartiesPage>([]);
        Assert.Contains(place.Screen.Parts<MudChip<string>>(), c => c.Color == Color.Warning);

        await place.AnswerAsync(() => place.Screen.Parts<MudIconButton>().Single(b => Convert.Equals(b.UserAttributes.GetValueOrDefault("title"))).OnClick.InvokeAsync(new()), sure);

        Assert.Equal(sure ? [Id] : [], place.Made);
        Assert.Equal(sure ? 2 : 1, place.Listed.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_company_card_asks_before_it_makes_a_customer(bool sure)
    {
        await using var place = new Place(customer: false, candidate: true);
        await place.ShowAsync<PartyCardPage>(new() { [nameof(PartyCardPage.Id)] = Id });
        Assert.Contains(place.Screen.Parts<MudChip<string>>(), c => c.Color == Color.Warning);

        await place.AnswerAsync(() => place.Screen.Button(Convert).OnClick.InvokeAsync(new()), sure);

        Assert.Equal(sure ? [Id] : [], place.Made);
        Assert.Equal(sure ? 0 : 1, place.Screen.Buttons(Convert).Count);
        Assert.Equal(sure ? 0 : 1, place.Screen.Parts<MudChip<string>>().Count(c => c.Color == Color.Warning));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task Only_a_candidate_is_offered_it_and_only_to_who_may_manage(bool customer, bool candidate, bool manages)
    {
        await using var place = new Place(customer, candidate, manages);
        await place.ShowAsync<PartiesPage>([]);
        await place.ShowAsync<PartyCardPage>(new() { [nameof(PartyCardPage.Id)] = Id });

        Assert.Empty(place.Screen.Buttons(Convert));
        Assert.DoesNotContain(place.Screen.Parts<MudIconButton>(), b => Convert.Equals(b.UserAttributes.GetValueOrDefault("title")));
    }

    private static MudRadioGroup<CustomerSide> Side(Place place) => place.Screen.Parts<MudRadioGroup<CustomerSide>>().Single();

    private static MudRadio<CustomerSide> CandidateChoice(Place place) => place.Screen.Parts<MudRadio<CustomerSide>>()[1];

    private sealed class Place : IAsyncDisposable
    {
        private bool drawn;

        public Place(bool customer, bool candidate, bool manages = true, bool? was = null)
        {
            Card = new(Id, "C-000007", "Çelik Rulman", PartyKind.Company, null, null, null, null, null, customer, true, true, DateTimeOffset.UnixEpoch, null, Opened, candidate, was ?? customer);
            Screen = ComponentRenderer.CreateFor([PartiesPermissions.PartiesView, .. manages ? [PartiesPermissions.PartiesManage] : Array.Empty<string>()], services =>
            {
                services.AddCascadingValue(_ => Breakpoint.Lg);
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(System.Reflection.DispatchProxy.Create<IFileDownloader, FieldMessageTests.NoCalls>());
                services.AddSingleton(Fake.Of<IPartiesClient>(async (name, args) =>
                {
                    if (name != nameof(IPartiesClient.CreateAsync))
                    {
                        return Answer(name, args);
                    }

                    Saved.Add((SavePartyRequest)args[0]!);
                    return await Created!();
                }));
            });
        }

        public ComponentRenderer Screen { get; }

        public PartySummary Card { get; private set; }

        public List<SavePartyRequest> Saved { get; } = [];

        /// <summary>What a new card is answered with.</summary>
        public Func<Task<ApiResult<PartySummary>>>? Created { get; init; }

        public List<Guid> Made { get; } = [];

        public List<(string? Query, string? Role)> Listed { get; } = [];

        private object Answer(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IPartiesClient.GetAsync):
                    return ApiResult<PartySummary>.Success(Card);
                case nameof(IPartiesClient.UpdateAsync):
                    Saved.Add((SavePartyRequest)args[1]!);
                    return ApiResult<PartySummary>.Success(Card);
                case nameof(IPartiesClient.MakeCustomerAsync):
                    Made.Add((Guid)args[0]!);
                    Card = Card with { IsCustomer = true, IsCandidate = false };
                    return ApiResult<PartySummary>.Success(Card);
                case nameof(IPartiesClient.ListAsync):
                    Listed.Add(((string?)args[0], (string?)args[1]));
                    return ApiResult<IReadOnlyList<PartyListItem>>.Success(
                        [new(Card.Id, Card.Code, Card.Title, Card.Kind, Card.IsCustomer, Card.IsSupplier, Card.IsActive, IsCandidate: Card.IsCandidate)]);
                default:
                    throw new NotSupportedException(name);
            }
        }

        public async Task<HtmlRootComponent> ShowAsync<T>(Dictionary<string, object?> parameters) where T : IComponent
        {
            await ProvidersAsync();
            return await Screen.ShowAsync<T>(parameters);
        }

        public async Task OpenWindowAsync(PartySummary? card)
        {
            await ProvidersAsync();
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<PartyFormDialog>("Cari", new DialogParameters { [nameof(PartyFormDialog.Party)] = card }));
        }

        private async Task ProvidersAsync()
        {
            if (!drawn)
            {
                drawn = true;
                await Screen.ShowAsync<MudPopoverProvider>([]);
                await Screen.ShowAsync<MudDialogProvider>([]);
            }
        }

        /// <summary>Presses what asks first, and answers the question.</summary>
        public async Task AnswerAsync(Func<Task> press, bool sure)
        {
            var pressed = Screen.RunAsync(press);
            for (var i = 0; i < 200 && Screen.Parts<MudDialogContainer>().Count == 0; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            await Screen.RunAsync(() => Screen.Button(sure ? Convert : "Vazgeç", first: false).OnClick.InvokeAsync(new()));
            await pressed;
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
