using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Catalog;
using Otomasyon.Web.Ui.Parties;

namespace Otomasyon.IntegrationTests;

/// <summary>The card window while what it shows by name is still being read: it says nothing false, and a save keeps what the card has.</summary>
public sealed class ProductFormWindowTests
{
    private const string BaseCodeUnread = "Kartın ana kodu okunamadı";

    private static readonly BaseCodeSummary Base = new(Guid.NewGuid(), "6205", "6205", Guid.NewGuid(), []);
    private static readonly ProductSummary Card = new(
        Guid.NewGuid(), "RLM-1", Base.CategoryId, Base.Id, Guid.NewGuid(), "6205", "6205", "Rulman", Guid.NewGuid(), TrackingType.None,
        Guid.NewGuid(), null, null, null, true, [], [], [], [], DateTimeOffset.UnixEpoch, null, [1]);

    /// <summary>The supplier box draws ten and says that there are more; it asks for the active suppliers alone.</summary>
    [Fact]
    public async Task The_supplier_box_says_when_there_are_more()
    {
        await using var place = new Place();
        var lists = await place.Screen.ShowAsync<MudPopoverProvider>([]);
        await place.OpenAsync();
        await place.Screen.SendAsync("oninput", new ChangeEventArgs { Value = "cari" });
        var box = place.SupplierBox();
        await place.Screen.RunAsync(() => (Task)box.GetType().GetMethod("OpenMenuAsync")!.Invoke(box, null)!);

        var html = await place.Screen.HtmlAsync(lists);
        Assert.Equal(10, html.Split("Cari 0").Length - 1);
        Assert.Contains("İlk 10 cari gösteriliyor; aramayı daraltın.", html, StringComparison.Ordinal);
        Assert.Equal(["cari", PartyRoles.Supplier, true], place.Asked[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_base_code_is_called_unread_only_once_its_reading_has_failed(bool comes)
    {
        var answer = new TaskCompletionSource();
        await using var place = new Place { BaseCodes = answer.Task, BaseCodesCome = comes };
        var window = await place.OpenAsync();
        Assert.DoesNotContain(BaseCodeUnread, await place.Screen.HtmlAsync(window), StringComparison.Ordinal);

        answer.SetResult();
        await place.Screen.RunAsync(() => Task.CompletedTask);
        Assert.Equal(!comes, (await place.Screen.HtmlAsync(window)).Contains(BaseCodeUnread, StringComparison.Ordinal));
    }

    /// <summary>The window is longer than the screen: why the card is not saved stands beside Kaydet.</summary>
    [Fact]
    public async Task A_refused_save_is_said_beside_the_buttons()
    {
        await using var place = new Place();
        var window = await place.OpenAsync();
        await place.Screen.ClickAsync("Kaydet");

        DialogRefusalTests.AssertBesideTheButtons("Kaydedilemedi.", await place.Screen.HtmlAsync(window));
    }

    /// <summary>Kaydet pressed before the supplier's name has come does not take the supplier off the card.</summary>
    [Fact]
    public async Task The_supplier_stays_on_a_card_saved_before_its_name_has_come()
    {
        await using var place = new Place { SupplierName = new TaskCompletionSource().Task };
        await place.OpenAsync();
        await place.Screen.ClickAsync("Kaydet");

        Assert.Equal(Card.PreferredSupplierId, Assert.Single(place.Saved).PreferredSupplierId);
    }

    /// <summary>The name that comes late does not put the supplier back whom the user has taken off meanwhile.</summary>
    [Fact]
    public async Task A_supplier_taken_off_meanwhile_does_not_come_back_with_its_name()
    {
        var answer = new TaskCompletionSource();
        await using var place = new Place { SupplierName = answer.Task };
        await place.OpenAsync();
        var box = place.SupplierBox();
        var changed = box.GetType().GetProperty("ValueChanged")!.GetValue(box)!;
        await place.Screen.RunAsync(() => (Task)changed.GetType().GetMethods().Single(m => m.Name == "InvokeAsync" && m.GetParameters().Length == 1).Invoke(changed, [null])!);
        answer.SetResult();
        await place.Screen.ClickAsync("Kaydet");

        Assert.Null(Assert.Single(place.Saved).PreferredSupplierId);
    }

    private sealed class Place : IAsyncDisposable
    {
        public Place() => Screen = ComponentRenderer.CreateFor([], services =>
        {
            services.AddSingleton(Fake.Of<ICatalogClient>(async (name, args) =>
            {
                switch (name)
                {
                    case nameof(ICatalogClient.SearchBaseCodesAsync):
                        await BaseCodes;
                        return BaseCodesCome ? ApiResult<IReadOnlyList<BaseCodeSummary>>.Success([Base]) : ApiResult<IReadOnlyList<BaseCodeSummary>>.Failed(["Bağlantı yok."]);
                    case nameof(ICatalogClient.UpdateProductAsync):
                        Saved.Add((SaveProductRequest)args[1]!);
                        return ApiResult<ProductSummary>.Failed(["Kaydedilemedi."]);
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<IPartiesClient>(async (name, args) =>
            {
                if (name == nameof(IPartiesClient.GetAsync))
                {
                    await SupplierName;
                    return ApiResult<PartySummary>.Failed(["Bağlantı yok."]);
                }

                Asked.Add(args);
                return ApiResult<IReadOnlyList<PartyListItem>>.Success([.. Enumerable.Range(1, 11).Select(n =>
                    new PartyListItem(Guid.NewGuid(), $"C-{n}", $"Cari {n:D3}", PartyKind.Company, false, true, true))]);
            }));
            services.AddSingleton(Fake.Of<IEquivalenceClient>((_, _) => Task.FromResult<object>(ApiResult<ProductEquivalents>.Failed(["Bağlantı yok."]))));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success([]))));
        });

        public ComponentRenderer Screen { get; }

        /// <summary>The base codes are answered once this is done.</summary>
        public Task BaseCodes { get; init; } = Task.CompletedTask;

        public bool BaseCodesCome { get; init; } = true;

        /// <summary>The card's supplier is answered once this is done.</summary>
        public Task SupplierName { get; init; } = Task.CompletedTask;

        public List<object?[]> Asked { get; } = [];

        public List<SaveProductRequest> Saved { get; } = [];

        public async Task<HtmlRootComponent> OpenAsync()
        {
            var window = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.RunAsync(() => Screen.Service<IDialogService>().ShowAsync<ProductFormDialog>("Kart", new DialogParameters { ["Product"] = Card }));
            return window;
        }

        /// <summary>The box whose items are the window's own.</summary>
        public IComponent SupplierBox() => Screen.Parts<IComponent>().Single(p =>
            p.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(MudAutocomplete<>)
            && type.GetProperty("Label")!.GetValue(p) is "Tercih edilen tedarikçi");

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
