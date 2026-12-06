using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>A table change raises the version and the background recompute re-keys the cards it reaches.</summary>
public sealed class EquivalenceRecomputeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_dictionary_entry_re_keys_the_cards_it_reaches_and_publishes_them()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var feed = factory.Services.GetRequiredService<CatalogChangeFeed>();
        var recomputed = new List<Guid>();
        void Record(IReadOnlyList<Guid> ids)
        {
            lock (recomputed)
            {
                recomputed.AddRange(ids);
            }
        }

        var card = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ"));
        var waiting = await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);
        var before = await factory.VersionAsync();
        feed.Recomputed += Record;
        try
        {
            await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));
            await factory.RecomputeAsync();
        }
        finally
        {
            feed.Recomputed -= Record;
        }

        var after = await admin.CardAsync(card.Id);
        var status = await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);

        Assert.Equal(ParseStatus.Ambiguous, card.ParseStatus);
        Assert.True(waiting!.UndefinedAffixes >= 1);
        Assert.Equal(("6204|KAPAK-2", ParseStatus.Parsed), (after.EquivalenceKey, after.ParseStatus));
        Assert.True(status!.Version > before);
        Assert.Equal(0, status.PendingCards);
        lock (recomputed)
        {
            Assert.Contains(card.Id, recomputed);
        }
    }

    /// <summary>Owner ruling S1: an affix's effect is changed on the screen and the keys follow, both ways.</summary>
    [Fact]
    public async Task Making_W33_determining_separates_22210_E_W33_from_22210_E_and_undoing_it_joins_them_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("E", setup.Category.Id));
        var w33 = await admin.CreateAffixAsync(EquivalenceTestData.Affix("W33", setup.Category.Id));
        var plain = await admin.CreateProductAsync(setup.ProductRequest("22210 E"));
        var grooved = await admin.CreateProductAsync(setup.ProductRequest("22210 E W33"));

        var determining = await PutAffixAsync(admin, w33, ["W33"], AffixEffect.Determining);
        await factory.RecomputeAsync();
        var apart = (await admin.CardAsync(plain.Id), await admin.CardAsync(grooved.Id));
        await PutAffixAsync(admin, determining, [], AffixEffect.Neutral);
        await factory.RecomputeAsync();
        var together = (await admin.CardAsync(plain.Id), await admin.CardAsync(grooved.Id));

        Assert.Equal(plain.EquivalenceKey, grooved.EquivalenceKey);
        Assert.NotNull(plain.EquivalenceKey);
        Assert.Equal("22210|W33", apart.Item2.EquivalenceKey);
        Assert.NotEqual(apart.Item1.EquivalenceKey, apart.Item2.EquivalenceKey);
        Assert.Equal(together.Item1.EquivalenceKey, together.Item2.EquivalenceKey);
        Assert.Equal(plain.EquivalenceKey, together.Item2.EquivalenceKey);
    }

    [Fact]
    public async Task Cards_left_behind_by_a_crash_are_found_by_the_next_run()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6305"));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            await db.Products.Where(p => p.Id == card.Id).ExecuteUpdateAsync(
                s => s.SetProperty(p => p.KeyVersion, 0).SetProperty(p => p.EquivalenceKey, (string?)null).SetProperty(p => p.ParseStatus, ParseStatus.Pending), Ct);
        }

        await factory.RecomputeAsync();
        var after = await admin.CardAsync(card.Id);

        Assert.Equal(("6305|", ParseStatus.Parsed), (after.EquivalenceKey, after.ParseStatus));
        await using var check = factory.Services.CreateAsyncScope();
        var stamped = await check.ServiceProvider.GetRequiredService<CatalogDbContext>().Products.Where(p => p.Id == card.Id).Select(p => p.KeyVersion).SingleAsync(Ct);
        Assert.Equal(await factory.VersionAsync(), stamped);
    }

    [Fact]
    public async Task Switching_a_category_to_kept_by_hand_and_back_re_keys_its_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var setup = (await admin.CreateSetupAsync()) with { Category = category };
        var card = await admin.CreateProductAsync(setup.ProductRequest("6008"));
        var before = await factory.VersionAsync();

        await SetModeAsync(admin, category, EquivalenceMode.Manual);
        await factory.RecomputeAsync();
        var manual = await admin.CardAsync(card.Id);
        await SetModeAsync(admin, category, EquivalenceMode.Automatic);
        await factory.RecomputeAsync();
        var automatic = await admin.CardAsync(card.Id);

        Assert.Equal(before + 2, await factory.VersionAsync());
        Assert.Equal((null, ParseStatus.Manual), (manual.EquivalenceKey, manual.ParseStatus));
        Assert.Equal(("6008|", ParseStatus.Parsed), (automatic.EquivalenceKey, automatic.ParseStatus));
    }

    [Fact]
    public async Task A_belt_profile_change_raises_the_version_and_a_renamed_category_does_not()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var category = await admin.CreateCategoryAsync();
        var before = await factory.VersionAsync();

        using var renamed = await admin.PutAsJsonAsync(
            $"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name + " 2", category.CodePrefix), Ct);
        var afterRename = await factory.VersionAsync();
        await admin.PostAsync<BeltProfileSummary>("/api/belt-profiles", new SaveBeltProfileRequest("ZX" + Random.Shared.Next(100, 999), BeltKind.Classic, BeltStructure.Plain, 17, 11, BeltLengthType.Li));
        var afterProfile = await factory.VersionAsync();

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(before, afterRename);
        Assert.Equal(before + 1, afterProfile);
    }

    [Fact]
    public async Task The_status_is_seen_with_the_view_permission_and_a_full_recompute_needs_manage()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, viewer) = await factory.SignedInWithAsync(admin, "esdegerlik-goren", CatalogPermissions.EquivalenceView);
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6012"));
        var before = await factory.VersionAsync();

        var status = await viewer.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);
        using var refused = await viewer.PostAsync("/api/equivalence/recompute", null, Ct);
        using var full = await admin.PostAsync("/api/equivalence/recompute", null, Ct);
        await factory.RecomputeAsync();
        var after = await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);

        Assert.Equal(before, status!.Version);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        Assert.Equal((before + 1, 0), (after!.Version, after.PendingCards));
        Assert.Equal("6012|", (await admin.CardAsync(card.Id)).EquivalenceKey);
        viewer.Dispose();
    }

    /// <summary>Review 07 I1: a dictionary edit elsewhere leaves an open card editor's row version valid.</summary>
    [Fact]
    public async Task An_unrelated_dictionary_edit_does_not_make_an_open_card_stale()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateCategoryAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ"));
        var opened = await admin.CardAsync(card.Id);

        await admin.CreateAffixAsync(EquivalenceTestData.Affix("XY9", other.Id));
        await factory.RecomputeAsync();
        using var saved = await admin.PutAsJsonAsync(
            $"/api/products/{card.Id}", setup.ProductRequest("6204 ZZ", "Düzenlendi") with { RowVersion = opened.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    /// <summary>Review 07 I1: the recompute re-keying the card itself is not an edit of the card.</summary>
    [Fact]
    public async Task A_recompute_of_the_open_card_does_not_make_its_editor_stale()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ"));
        var opened = await admin.CardAsync(card.Id);

        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));
        await factory.RecomputeAsync();
        var rekeyed = await admin.CardAsync(card.Id);
        using var saved = await admin.PutAsJsonAsync(
            $"/api/products/{card.Id}", setup.ProductRequest("6204 ZZ", "Düzenlendi") with { RowVersion = opened.RowVersion }, Ct);
        var after = await saved.Content.ReadFromJsonAsync<ProductSummary>(Ct);
        using var stale = await admin.PutAsJsonAsync(
            $"/api/products/{card.Id}", setup.ProductRequest("6204 ZZ", "Yine") with { RowVersion = opened.RowVersion }, Ct);

        Assert.Equal("6204|KAPAK-2", rekeyed.EquivalenceKey);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(("Düzenlendi", "6204|KAPAK-2"), (after!.Name, after.EquivalenceKey));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    /// <summary>
    /// Review 07 I2: a card never computed (written before the engine, or by an import) is pending whatever its stamp,
    /// so a scoped change elsewhere cannot mark it current.
    /// </summary>
    [Fact]
    public async Task A_card_never_computed_is_pending_even_when_its_stamp_is_current()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateCategoryAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6306"));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("XY8", other.Id));
        await factory.RecomputeAsync();
        var version = await factory.VersionAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            await db.Products.Where(p => p.Id == card.Id).ExecuteUpdateAsync(
                s => s.SetProperty(p => p.KeyVersion, version).SetProperty(p => p.EquivalenceKey, (string?)null).SetProperty(p => p.ParseStatus, ParseStatus.Pending), Ct);
        }

        var waiting = await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct);
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("XY7", other.Id));
        await factory.RecomputeAsync();
        var after = await admin.CardAsync(card.Id);

        Assert.True(waiting!.PendingCards >= 1);
        Assert.Equal(("6306|", ParseStatus.Parsed), (after.EquivalenceKey, after.ParseStatus));
    }

    /// <summary>Review 07 I4: four 40-letter classes make a key longer than its column; the card is Belirsiz, not a 500, and the queue moves on.</summary>
    [Fact]
    public async Task A_key_too_long_for_its_column_leaves_the_card_ambiguous_and_the_queue_moves_on()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var longCard = await admin.CreateProductAsync(setup.ProductRequest("6204 XQ9"));
        var shielded = await admin.CreateProductAsync(setup.ProductRequest("6205 ZZ"));
        var classes = Enumerable.Range(1, 4).Select(i => new string((char)('A' + i), 40)).ToArray();

        await admin.CreateAffixAsync(EquivalenceTestData.Affix("XQ9", setup.Category.Id, classes));
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("ZZ", setup.Category.Id, "KAPAK-2"));
        await factory.RecomputeAsync();
        using var created = await admin.PostAsJsonAsync("/api/products", setup.ProductRequest("6206 XQ9"), Ct);
        var newCard = await created.Content.ReadFromJsonAsync<ProductSummary>(Ct);

        Assert.Equal((null, ParseStatus.Ambiguous), ((await admin.CardAsync(longCard.Id)).EquivalenceKey, (await admin.CardAsync(longCard.Id)).ParseStatus));
        Assert.Equal("6205|KAPAK-2", (await admin.CardAsync(shielded.Id)).EquivalenceKey);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(ParseStatus.Ambiguous, newCard!.ParseStatus);
        Assert.Equal(0, (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!.PendingCards);
    }

    /// <summary>
    /// Review 07 I4: a card the database refuses does not hold back the rest; it is marked Belirsiz at the version and a
    /// later full recompute reads it again.
    /// </summary>
    [Fact]
    public async Task A_card_the_database_refuses_does_not_stop_the_others()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var refused = await admin.CreateProductAsync(setup.ProductRequest("6207 QZ"));
        var other = await admin.CreateProductAsync(setup.ProductRequest("6208 QZ"));
        await ExecuteAsync(
            $"ALTER TABLE [catalog].[Products] WITH NOCHECK ADD CONSTRAINT [CK_Test_Refuse] CHECK ([Id] <> '{refused.Id}' OR [EquivalenceKey] IS NULL);");
        try
        {
            await admin.CreateAffixAsync(EquivalenceTestData.Affix("QZ", setup.Category.Id, "KAPAK-Q"));
            await factory.RecomputeAsync();
            var whileRefused = (await admin.CardAsync(refused.Id), await admin.CardAsync(other.Id));

            Assert.Equal(ParseStatus.Ambiguous, whileRefused.Item1.ParseStatus);
            Assert.Equal("6208|KAPAK-Q", whileRefused.Item2.EquivalenceKey);
            Assert.Null(whileRefused.Item1.EquivalenceKey);
            Assert.Equal(0, (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!.PendingCards);
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE [catalog].[Products] DROP CONSTRAINT [CK_Test_Refuse];");
        }

        using (await admin.PostAsync("/api/equivalence/recompute", null, Ct))
        {
        }

        await factory.RecomputeAsync();
        Assert.Equal("6207|KAPAK-Q", (await admin.CardAsync(refused.Id)).EquivalenceKey);
    }

    /// <summary>
    /// Review 07 domain I8: a card saved while its prefix was unknown has no base code, or a hand-chosen one. Once the
    /// prefix is in the dictionary the recompute derives the base code as a save would, opening it once (S3).
    /// </summary>
    [Fact]
    public async Task A_recompute_that_can_now_read_the_base_code_sets_it_as_a_save_would()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var other = await admin.CreateBrandAsync();
        var chosen = await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("777", setup.Category.Id));
        var bare = await admin.CreateProductAsync(setup.ProductRequest("QZ-30206"));
        var again = await admin.CreateProductAsync(setup.ProductRequest("QZ-30206") with { BrandId = other.Id });
        var handPicked = await admin.CreateProductAsync(setup.ProductRequest("QZ-30207") with { BaseCodeId = chosen.Id });

        await admin.CreateAffixAsync(new SaveAffixDefinitionRequest("QZ", AffixPosition.Prefix, setup.Category.Id, null, [], AffixEffect.Neutral));
        await factory.RecomputeAsync();
        var codes = await admin.GetFromJsonAsync<List<BaseCodeSummary>>($"/api/base-codes?categoryId={setup.Category.Id}", Ct);
        var after = (await admin.CardAsync(bare.Id), await admin.CardAsync(again.Id), await admin.CardAsync(handPicked.Id));
        using var save = await admin.PutAsJsonAsync($"/api/products/{handPicked.Id}", setup.ProductRequest("QZ-30207") with
        {
            BaseCodeId = after.Item3.BaseCodeId,
            RowVersion = after.Item3.RowVersion,
        }, Ct);

        Assert.Equal((null, null, chosen.Id), (bare.BaseCodeId, again.BaseCodeId, handPicked.BaseCodeId));
        Assert.Equal(("30206|", ParseStatus.Parsed), (after.Item1.EquivalenceKey, after.Item1.ParseStatus));
        Assert.Equal(Assert.Single(codes!, c => c.Code == "30206").Id, after.Item1.BaseCodeId);
        Assert.Equal(after.Item1.BaseCodeId, after.Item2.BaseCodeId);
        Assert.Equal(Assert.Single(codes!, c => c.Code == "30207").Id, after.Item3.BaseCodeId);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
    }

    /// <summary>
    /// Review 07 platform M1: the brand name written in front of the code is dropped, so renaming the brand re-keys its
    /// cards; making it passive does not.
    /// </summary>
    [Fact]
    public async Task Renaming_a_brand_re_keys_the_cards_that_write_its_name_in_front()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var letters = string.Concat(Guid.NewGuid().ToString("N").Where(char.IsAsciiLetter).Take(6)).ToUpperInvariant().PadRight(6, 'Q');
        var brand = await admin.CreateBrandAsync("QB" + letters);
        var card = await admin.CreateProductAsync(setup.ProductRequest($"QB{letters} 6206") with { BrandId = brand.Id });

        using (await admin.PutAsJsonAsync($"/api/brands/{brand.Id}", new SaveBrandRequest("QC" + letters), Ct))
        {
        }

        await factory.RecomputeAsync();
        var renamed = await admin.CardAsync(card.Id);
        var before = await factory.VersionAsync();
        using (await admin.PutAsJsonAsync($"/api/brands/{brand.Id}", new SaveBrandRequest("QC" + letters, IsActive: false), Ct))
        {
        }

        var passive = await factory.VersionAsync();

        Assert.Equal("6206|", card.EquivalenceKey);
        Assert.Equal(ParseStatus.Ambiguous, renamed.ParseStatus);
        Assert.Equal(before, passive);
    }

    /// <summary>
    /// Fix-round review N1: a change keeps one row per reach holding the highest version, so a day of edits in one
    /// category leaves one row for it, and the cards it reaches are still re-keyed.
    /// </summary>
    [Fact]
    public async Task Many_changes_in_one_category_keep_one_reach_row_and_still_re_key_its_cards()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("6204 QK1"));
        for (var i = 0; i < 5; i++)
        {
            await admin.CreateAffixAsync(EquivalenceTestData.Affix($"QK{i + 1}", setup.Category.Id, "KAPAK-Q"));
        }

        await factory.RecomputeAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM [catalog].[EquivalenceReaches] WHERE [CategoryId] = {setup.Category.Id}")
            .SingleAsync(Ct);

        Assert.Equal(1, rows);
        Assert.Equal("6204|KAPAK-Q", (await admin.CardAsync(card.Id)).EquivalenceKey);
    }

    /// <summary>
    /// Fix-round review N7: a run goes on from the last card it read instead of starting over, so a card that cannot be
    /// re-keyed or marked does not stop the cards after it, and the run still ends.
    /// </summary>
    [Fact]
    public async Task A_run_goes_on_past_a_stuck_card_to_the_cards_after_it()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        List<Guid> cards = [];
        foreach (var designation in new[] { "6201 QS", "6202 QS", "6203 QS" })
        {
            cards.Add((await admin.CreateProductAsync(setup.ProductRequest(designation))).Id);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            cards = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products
                .Where(p => cards.Contains(p.Id)).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(Ct);
        }

        var ids = string.Join(", ", cards.Select(id => $"'{id}'"));
        await ExecuteAsync($"UPDATE [catalog].[Products] SET [ParseStatus] = 0 WHERE [Id] IN ({ids});");
        await ExecuteAsync(
            $"ALTER TABLE [catalog].[Products] WITH NOCHECK ADD CONSTRAINT [CK_Test_Stuck] CHECK ([Id] <> '{cards[0]}' OR [ParseStatus] = 0);");
        try
        {
            await factory.Services.GetRequiredService<EquivalenceRecomputeService>().RunPendingAsync(Ct, batchSize: 1);

            Assert.Equal(ParseStatus.Pending, (await admin.CardAsync(cards[0])).ParseStatus);
            Assert.Equal(ParseStatus.Ambiguous, (await admin.CardAsync(cards[1])).ParseStatus);
            Assert.Equal(ParseStatus.Ambiguous, (await admin.CardAsync(cards[2])).ParseStatus);
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE [catalog].[Products] DROP CONSTRAINT [CK_Test_Stuck];");
        }

        await factory.RecomputeAsync();
        Assert.Equal(ParseStatus.Ambiguous, (await admin.CardAsync(cards[0])).ParseStatus);
    }

    /// <summary>
    /// Fix-round 2 review R4: a reach's version only goes up, so a raise that writes after a newer one (two raises
    /// outside a transaction) cannot lower it and leave cards stamped in between unreached.
    /// </summary>
    [Fact]
    public async Task A_raise_never_lowers_a_reach_version()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.CreateAffixAsync(EquivalenceTestData.Affix("QR1", setup.Category.Id, "KAPAK-Q"));
        var newer = await factory.VersionAsync() + 1_000;
        await ExecuteAsync($"UPDATE [catalog].[EquivalenceReaches] SET [Version] = {newer} WHERE [CategoryId] = '{setup.Category.Id}' AND [BrandId] IS NULL;");

        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EquivalenceVersions>().RaiseAsync([new EquivalenceScope(setup.Category.Id, null)], Ct);
        var version = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database
            .SqlQuery<long>($"SELECT [Version] AS [Value] FROM [catalog].[EquivalenceReaches] WHERE [CategoryId] = {setup.Category.Id} AND [BrandId] IS NULL")
            .SingleAsync(Ct);

        Assert.Equal(newer, version);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private static async Task<AffixDefinitionSummary> PutAffixAsync(HttpClient admin, AffixDefinitionSummary affix, string[] classes, AffixEffect effect)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/affixes/{affix.Id}",
            new SaveAffixDefinitionRequest(affix.Token, affix.Position, affix.CategoryId, affix.BrandId, classes, effect, affix.Description, affix.IsActive, affix.RowVersion),
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AffixDefinitionSummary>(Ct))!;
    }

    private static async Task SetModeAsync(HttpClient admin, CategorySummary category, EquivalenceMode mode)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/categories/{category.Id}", new SaveCategoryRequest(category.Name, category.CodePrefix, EquivalenceMode: mode), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
