using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The window of a new card sends its form again after a lost answer: the key makes one card, and every answer is that card. Its
/// barcodes are unique and are checked before the save, so a repeat meets its own card there and must not take it for another one.
/// </summary>
public sealed class ProductRepeatTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_form_sent_again_answers_its_card_in_full_and_writes_nothing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (box, branch) = (await admin.CreateUnitAsync(), await admin.CreateBranchAsync());
        var (_, viewer) = await factory.SignedInWithAsync(admin, "kart.gorur", CatalogPermissions.ProductsView);
        var (_, manager) = await factory.SignedInWithAsync(admin, "kart.fiyatsiz", CatalogPermissions.ProductsView, CatalogPermissions.ProductsManage);
        using var viewerClient = viewer;
        using var managerClient = manager;
        var form = setup.ProductRequest("6204 ZZ", "Rulman") with
        {
            ListPrice = 125.5m,
            Currency = "USD",
            Note = "Raf AB01",
            Barcodes = [NewBarcode(), NewBarcode()],
            AltCodes = [new("180204", AltCodeKind.Old)],
            Units = [new(box.Id, 10)],
            LocationLevels = [new(branch.Id, 5, 20)],
            IdempotencyKey = NewKey(),
        };

        using var saved = new Saves(factory);
        var made = await admin.CreateProductAsync(form);
        using var again = await admin.PostAsJsonAsync("/api/products", form, Ct);
        using var unpriced = await manager.PostAsJsonAsync("/api/products", form, Ct);
        using var refused = await viewer.PostAsJsonAsync("/api/products", form, Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden), (again.StatusCode, unpriced.StatusCode, refused.StatusCode));
        Assert.Equal(await admin.GetStringAsync($"/api/products/{made.Id}", Ct), await again.Content.ReadAsStringAsync(Ct));
        Assert.Equivalent(made, await again.Content.ReadFromJsonAsync<ProductSummary>(Ct), strict: true);
        Assert.Equivalent(made with { ListPrice = null, Currency = null }, await unpriced.Content.ReadFromJsonAsync<ProductSummary>(Ct), strict: true);
        Assert.Equal((2, 1, 1, 1, 125.5m), (made.Barcodes.Count, made.AltCodes.Count, made.Units.Count, made.LocationLevels.Count, made.ListPrice));

        // No event (the search index and the open screens hear of a card by it), no internal code, no base code.
        Assert.Equal([made.Id], saved.Cards);
        Assert.Equal(1, await LastNumberAsync(setup.Category.Id));
        Assert.Single((await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={setup.Category.Id}", Ct))!);
    }

    [Fact]
    public async Task A_form_sent_again_answers_its_card_as_it_stands_by_then()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (old, now) = (NewBarcode(), NewBarcode());
        var form = setup.ProductRequest("6205 ZZ") with { Barcodes = [old], IdempotencyKey = NewKey() };
        var made = await admin.CreateProductAsync(form);
        using var edited = await admin.PutAsJsonAsync(
            $"/api/products/{made.Id}", form with { Name = "Sonradan değişen", Barcodes = [now], IsActive = false, RowVersion = made.RowVersion }, Ct);
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        await admin.CreateProductAsync(setup.ProductRequest("6206 ZZ") with { Barcodes = [old] });

        using var again = await admin.PostAsJsonAsync("/api/products", form, Ct);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var card = (await again.Content.ReadFromJsonAsync<ProductSummary>(Ct))!;
        Assert.Equal((made.Id, made.InternalCode, "Sonradan değişen", false), (card.Id, card.InternalCode, card.Name, card.IsActive));
        Assert.Equal([now], card.Barcodes);
        Assert.Equal((await edited.Content.ReadFromJsonAsync<ProductSummary>(Ct))!.RowVersion, card.RowVersion);
    }

    /// <summary>A changed form comes with another key. Excel and older callers send none: each request is a card of its own, as before.</summary>
    [Fact]
    public async Task Another_key_makes_another_card_and_so_does_every_form_without_one()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var form = setup.ProductRequest("6207 ZZ");

        List<ProductSummary> cards =
        [
            await admin.CreateProductAsync(form with { IdempotencyKey = NewKey() }), await admin.CreateProductAsync(form with { IdempotencyKey = NewKey() }),
            await admin.CreateProductAsync(form), await admin.CreateProductAsync(form),
        ];

        Assert.Equal(4, cards.Select(c => c.Id).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 4).Select(n => $"{setup.Category.CodePrefix}-{n:D6}"), cards.Select(c => c.InternalCode));
    }

    /// <summary>
    /// The second request at every moment the first one can be in: in front of each command the first sends to the database, the same
    /// form is sent and answered in full. So the first meets the card in its checks (the barcode is taken), at the base code both
    /// open, or at the card itself, and none of them is a refusal.
    /// </summary>
    [Theory]
    [InlineData(CodeScheme.Standard, "62{0:00} ZZ", true)]
    [InlineData(CodeScheme.Standard, "62{0:00} ZZ", false)]
    [InlineData(CodeScheme.Standard, "KEÇE TAKIMI", true)]
    [InlineData(CodeScheme.Standard, "KEÇE TAKIMI", false)]
    [InlineData(CodeScheme.Belt, "SPC 5{0:00}0 Lw", true)]
    public async Task A_form_sent_again_at_any_moment_of_the_first_makes_one_card_and_both_are_answered_with_it(CodeScheme scheme, string code, bool barcode)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var profiles = await admin.PostAsync("/api/belt-profiles/load-defaults", null, Ct);
        var setup = (await admin.CreateSetupAsync()) with { Category = await admin.CreateCategoryAsync(scheme: scheme) };
        using var saved = new Saves(factory);
        List<string> moments = [];
        List<ProductSummary> cards = [];
        for (var moment = 1; ; moment++)
        {
            var form = setup.ProductRequest(string.Format(CultureInfo.InvariantCulture, code, moment)) with
            {
                Barcodes = barcode ? [NewBarcode()] : [], AltCodes = [new("ESKI-1", AltCodeKind.Old)], IdempotencyKey = NewKey(),
            };
            Task<HttpResponseMessage>? meanwhile = null;
            var sent = 0;
            using var commands = new CommandCounter(factory, "CatalogDbContext");
            commands.Before = sql =>
            {
                if (Interlocked.Increment(ref sent) == moment)
                {
                    moments.Add(sql);
                    meanwhile = Task.Run(() => admin.PostAsJsonAsync("/api/products", form, Ct), Ct);
                    meanwhile.GetAwaiter().GetResult();
                }
            };
            using var first = await admin.PostAsJsonAsync("/api/products", form, Ct);
            if (meanwhile is null)
            {
                cards.Add((await first.Content.ReadFromJsonAsync<ProductSummary>(Ct))!);
                break;
            }

            using var second = await meanwhile;
            cards.Add(await OneCardAsync(admin, [first, second], $"before {moments[^1]}"));
        }

        Assert.Contains(moments, m => m.Contains("INSERT INTO [catalog].[Products]", StringComparison.Ordinal));
        Assert.Equal(barcode, moments.Exists(m => m.StartsWith("SELECT", StringComparison.Ordinal) && m.Contains("[Barcode] ", StringComparison.Ordinal) && m.Contains("<>", StringComparison.Ordinal)));
        Assert.Equal(cards.Select(c => c.Id).Order(), saved.Cards.Order());
        Assert.Equal(
            cards.Select(c => c.BaseCodeId).OfType<Guid>().Distinct().Order(),
            (await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={setup.Category.Id}", Ct))!.Select(b => b.Id).Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_form_sent_many_times_at_once_makes_one_card(bool barcode)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        for (var round = 1; round <= 6; round++)
        {
            var form = setup.ProductRequest($"63{round:00} ZZ") with
            {
                Barcodes = barcode ? [NewBarcode(), NewBarcode()] : [], AltCodes = [new("ESKI-1", AltCodeKind.Old)], IdempotencyKey = NewKey(),
            };

            var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => admin.PostAsJsonAsync("/api/products", form, Ct)));
            await OneCardAsync(admin, answers, $"round {round}");
            foreach (var answer in answers)
            {
                answer.Dispose();
            }
        }

        Assert.Equal(6, (await admin.GetFromJsonAsync<List<ProductSummary>>($"/api/products?categoryId={setup.Category.Id}", Ct))!.Count);
    }

    /// <summary>A refused form made no card, so its key answers none: not when the checks find the barcode and not when the index does.</summary>
    [Fact]
    public async Task A_barcode_of_another_card_is_refused_with_a_key_too_and_the_form_may_go_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (taken, lost) = (NewBarcode(), NewBarcode());
        await admin.CreateProductAsync(setup.ProductRequest("6210 ZZ") with { Barcodes = [taken], IdempotencyKey = NewKey() });
        var form = setup.ProductRequest("6211 ZZ") with { Barcodes = [taken], IdempotencyKey = NewKey() };

        using var inTheChecks = await admin.PostAsJsonAsync("/api/products", form, Ct);
        await AssertRefusedAsync(inTheChecks, "barcodes", $"\"{taken}\" barkodu başka bir kartta kayıtlı.");

        using (var commands = new CommandCounter(factory, "CatalogDbContext"))
        {
            var other = setup.ProductRequest("6212 ZZ") with { Barcodes = [lost], IdempotencyKey = NewKey() };
            var armed = 1;
            commands.Before = sql =>
            {
                if (sql.Contains("INSERT INTO [catalog].[Products]", StringComparison.Ordinal) && Interlocked.Exchange(ref armed, 0) == 1)
                {
                    Task.Run(() => admin.CreateProductAsync(other), Ct).GetAwaiter().GetResult();
                }
            };
            using var atTheIndex = await admin.PostAsJsonAsync("/api/products", form with { Barcodes = [lost] }, Ct);
            await AssertRefusedAsync(atTheIndex, "barcodes", "Bu barkod başka bir kartta kayıtlı.");
        }

        var card = await admin.CreateProductAsync(form with { Barcodes = [NewBarcode()] });
        Assert.Equal("6211 ZZ", card.Designation);
    }

    [Fact]
    public async Task A_clash_of_internal_codes_is_not_taken_for_the_same_form()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await ExecuteAsync<object>( // the code the counter gives next is there already
            "INSERT INTO catalog.Products (Id, CompanyId, InternalCode, CategoryId, BrandId, Designation, NormalizedDesignation, Name, UnitId, TrackingType, IsActive, CreatedAt) " +
            $"SELECT NEWID(), CompanyId, CodePrefix + '-000001', Id, '{setup.Brand.Id}', 'X', 'X', 'X', '{setup.Unit.Id}', 0, 1, SYSDATETIMEOFFSET() " +
            $"FROM catalog.Categories WHERE Id = '{setup.Category.Id}'");
        var form = setup.ProductRequest("6213 ZZ") with { Barcodes = [NewBarcode()], IdempotencyKey = NewKey() };

        using var refused = await admin.PostAsJsonAsync("/api/products", form, Ct);

        await AssertRefusedAsync(refused, "internalCode", "İç kod başka bir kartla çakıştı; tekrar deneyin.");
        Assert.Equal($"{setup.Category.CodePrefix}-000002", (await admin.CreateProductAsync(form)).InternalCode);
    }

    [Theory]
    [InlineData("", "İşlem anahtarı gerekli.")]
    [InlineData("   ", "İşlem anahtarı gerekli.")]
    [InlineData("65", "İşlem anahtarı en çok 64 karakter olabilir.")]
    public async Task A_key_that_is_blank_or_too_long_is_refused_and_an_update_does_not_look_at_it(string key, string message)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var form = setup.ProductRequest("6214 ZZ") with { IdempotencyKey = key == "65" ? new string('a', 65) : key };

        using var refused = await admin.PostAsJsonAsync("/api/products", form, Ct);
        await AssertRefusedAsync(refused, "idempotencyKey", message);

        var card = await admin.CreateProductAsync(form with { IdempotencyKey = new string('a', 32) + NewKey() });
        using var updated = await admin.PutAsJsonAsync($"/api/products/{card.Id}", form, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    /// <summary>One of the answers made the card, the others found it: the same one, whole and once.</summary>
    private static async Task<ProductSummary> OneCardAsync(HttpClient admin, IReadOnlyList<HttpResponseMessage> answers, string when)
    {
        var said = await Task.WhenAll(answers.Select(a => a.Content.ReadAsStringAsync(Ct)));
        Assert.True(
            answers.Count(a => a.StatusCode == HttpStatusCode.Created) == 1 && answers.Count(a => a.StatusCode == HttpStatusCode.OK) == answers.Count - 1,
            $"{when}: {string.Join(" | ", answers.Zip(said, (a, text) => $"{(int)a.StatusCode} {text}"))}");
        var made = (await answers.Single(a => a.StatusCode == HttpStatusCode.Created).Content.ReadFromJsonAsync<ProductSummary>(Ct))!;
        var stands = await admin.GetStringAsync($"/api/products/{made.Id}", Ct);
        Assert.All(answers.Zip(said).Where(a => a.First.StatusCode == HttpStatusCode.OK), a => Assert.Equal(stands, a.Second));
        Assert.Equivalent(made, await admin.GetFromJsonAsync<ProductSummary>($"/api/products/{made.Id}", Ct), strict: true);
        Assert.Single(made.AltCodes);
        return made;
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string field, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var (name, messages) = Assert.Single((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!.Errors);
        Assert.Equal((field, message), (name, Assert.Single(messages)));
    }

    private Task<int> LastNumberAsync(Guid categoryId) =>
        ExecuteAsync<int>($"SELECT LastNumber FROM catalog.CategoryCounters WHERE CategoryId = '{categoryId}'");

    private async Task<T> ExecuteAsync<T>(string sql)
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static string NewBarcode() => "869" + Guid.NewGuid().ToString("N")[..10];

    private static string NewKey() => Guid.NewGuid().ToString("N");

    /// <summary>The cards the catalog told the rest of the system about while this lives.</summary>
    private sealed class Saves : IDisposable
    {
        private readonly CatalogChangeFeed feed;
        private readonly System.Collections.Concurrent.ConcurrentQueue<Guid> cards = new();

        public Saves(OtomasyonApiFactory factory)
        {
            feed = factory.Services.GetRequiredService<CatalogChangeFeed>();
            feed.Saved += cards.Enqueue;
        }

        public IReadOnlyList<Guid> Cards => [.. cards];

        public void Dispose() => feed.Saved -= cards.Enqueue;
    }
}
