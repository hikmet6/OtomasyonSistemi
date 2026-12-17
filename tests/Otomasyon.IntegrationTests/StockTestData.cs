using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A location with shelves, the five areas, a bearing category (storage condition tracked, lot allowed) and a grease
/// category (neither), whole and fractional units, and the administrator as the acting user. There is no write endpoint
/// for stock (issue 11 adds them), so the tests call the posting service from a scope; reads go through HTTP.
/// </summary>
internal sealed class StockWorld
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public required OtomasyonApiFactory Factory { get; init; }

    public required HttpClient Admin { get; init; }

    public required Guid AdminId { get; init; }

    public required BranchInfo Branch { get; init; }

    public required Dictionary<string, BinInfo> Bins { get; init; }

    public required IReadOnlyList<StorageConditionInfo> Conditions { get; init; }

    public required CategorySummary Bearings { get; init; }

    public required CategorySummary Grease { get; init; }

    public required BrandSummary Brand { get; init; }

    public required UnitSummary Piece { get; init; }

    public required UnitSummary Metre { get; init; }

    /// <summary>The supplier a receipt names when the test does not care which one (S3: every receipt names one).</summary>
    public required PartySummary Supplier { get; init; }

    /// <summary>The administrator, who may record prices and costs.</summary>
    public PostingActor Actor => new(AdminId, MayRecordPrice: true, MayRecordCost: true);

    public Guid Unspecified => Conditions.Single(c => c.IsUnspecified).Id;

    public Guid Boxed => Conditions.Single(c => c.Name == "Kutulu").Id;

    public Guid Open => Conditions.Single(c => c.Name == "Açık").Id;

    public Guid Condition(string name) => Conditions.Single(c => c.Name == name).Id;

    public BinInfo Bin(string code) => Bins[code];

    public BinInfo Area(BinKind kind) => Bins[BinAreas.CodeOf(kind)];

    public static async Task<StockWorld> CreateAsync(OtomasyonApiFactory factory, bool reservedArea = true, params string[] shelves) =>
        await CreateAsync(factory, await factory.SignedInAsAdministratorAsync(), reservedArea, shelves);

    /// <summary>A world built by an administrator client the test already holds (the device flow's first device, issue 17).</summary>
    public static async Task<StockWorld> CreateAsync(OtomasyonApiFactory factory, HttpClient admin, bool reservedArea = true, params string[] shelves)
    {
        var me = (await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct))!;
        var code = "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
        var branch = await InventoryTestData.CreateBranchAsync(admin, code, hasReservedArea: reservedArea);
        foreach (var shelf in shelves)
        {
            await InventoryTestData.CreateBinAsync(admin, branch.Id, shelf);
        }

        var bins = (await InventoryTestData.ListAsync(admin, branch.Id)).ToDictionary(b => b.Code);
        var conditions = (await admin.GetFromJsonAsync<List<StorageConditionInfo>>("/api/stock/conditions", Ct))!;
        var bearings = await admin.PostAsync<CategorySummary>(
            "/api/categories",
            new SaveCategoryRequest(CatalogTestData.NewName("Rulman"), CatalogTestData.NewPrefix(), TracksStorageCondition: true, AllowsLotNumber: true));
        var grease = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix()));
        return new StockWorld
        {
            Factory = factory,
            Admin = admin,
            AdminId = me.Id,
            Branch = branch,
            Bins = bins,
            Conditions = conditions,
            Bearings = bearings,
            Grease = grease,
            Brand = await admin.CreateBrandAsync(),
            Piece = await admin.CreateUnitAsync(CatalogTestData.NewName("Adet")),
            Metre = await admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName("Metre"), "m", AllowsFraction: true)),
            Supplier = await admin.CreatePartyAsync(isSupplier: true),
        };
    }

    /// <summary>A bearing card (condition tracked, lot allowed) in pieces, unless said otherwise.</summary>
    public Task<ProductSummary> BearingAsync(string? designation = null, IReadOnlyList<ProductUnit>? units = null, TrackingType tracking = TrackingType.None) =>
        Admin.CreateProductAsync(new SaveProductRequest(
            Bearings.Id, null, Brand.Id, designation ?? "62" + Random.Shared.Next(10, 99) + " ZZ " + Guid.NewGuid().ToString("N")[..4], null, Piece.Id,
            tracking, Units: units));

    /// <summary>A grease card (condition untracked), in metres when <paramref name="fractional"/>.</summary>
    public Task<ProductSummary> GreaseAsync(bool fractional = false) =>
        Admin.CreateProductAsync(new SaveProductRequest(
            Grease.Id, null, Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, fractional ? Metre.Id : Piece.Id));

    public async Task<PostingOutcome> PostAsync(PostingRequest request, PostingActor? actor = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IStockPosting>().PostAsync(request, actor ?? Actor, Ct);
    }

    public async Task<PostingOutcome> ReverseAsync(Guid movementId, string? reason, PostingActor? actor = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IStockPosting>().ReverseAsync(movementId, reason, actor ?? Actor, Ct);
    }

    /// <summary>Posts and fails the test unless it was posted.</summary>
    public async Task<PostedMovement> PostedAsync(PostingRequest request, PostingActor? actor = null)
    {
        var outcome = await PostAsync(request, actor);
        Assert.True(outcome.Succeeded, outcome.Failure?.ToString());
        return outcome.Posted!;
    }

    /// <summary>Receives goods into a bin (a Receipt with one line).</summary>
    public Task<PostedMovement> ReceiveAsync(
        Guid productId, string binCode, decimal quantity, DateOnly? date = null, Guid? condition = null, Guid? supplier = null, string? lot = null) =>
        PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(productId, quantity, To: new StockTarget(Bin(binCode).Id, condition), Batch: new NewBatch(date, lot, supplier ?? Supplier.Id))]));

    /// <summary>The batch of a purchase from the world's supplier.</summary>
    public NewBatch Bought(DateOnly? date = null, string? lot = null) => new(date, lot, Supplier.Id);

    public static PostingLine Out(Guid productId, decimal quantity, Guid? binId = null, Guid? branchId = null) =>
        new(productId, quantity, From: new StockSource(branchId, binId));

    public async Task<List<StockQuant>> QuantsAsync(Guid productId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants.AsNoTracking()
            .Where(q => q.ProductId == productId).ToListAsync(Ct);
    }

    public async Task<decimal> QuantityAsync(Guid productId, string binCode) =>
        (await QuantsAsync(productId)).Where(q => q.BinId == Bin(binCode).Id).Sum(q => q.Quantity);

    public async Task<List<StockMovementLine>> LinesAsync(Guid productId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await db.StockMovementLines.AsNoTracking()
            .Where(l => l.ProductId == productId)
            .Join(db.StockMovements, l => l.MovementId, m => m.Id, (l, m) => new { l, m.CreatedAt })
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.l.LineNo).Select(x => x.l).ToListAsync(Ct);
    }

    public async Task<StockMovement> MovementAsync(Guid movementId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements.AsNoTracking()
            .Include(m => m.Lines).SingleAsync(m => m.Id == movementId, Ct);
    }

    public async Task<Batch> BatchAsync(Guid batchId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Batches.AsNoTracking().SingleAsync(b => b.Id == batchId, Ct);
    }

    /// <summary>Writes the count lock straight into the bin (issue 12 sets it through its count).</summary>
    public async Task SetCountLockAsync(string binCode, Guid? countId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins
            .Where(b => b.Id == Bin(binCode).Id)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.CountLockId, countId), Ct);
    }

    /// <summary>Makes a bin inactive straight in the table, past the bin rules (a state the rules alone never reach).</summary>
    public async Task SetInactiveByHandAsync(string binCode)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins
            .Where(b => b.Id == Bin(binCode).Id)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.IsActive, false), Ct);
    }

    /// <summary>
    /// The ledger and the balances agree for the card: per balance key (bin, batch, condition, document) the lines put in
    /// minus the lines taken out equal the balance, no balance is below zero, and no ledger key is left without its row.
    /// </summary>
    public async Task AssertLedgerMatchesBalancesAsync(Guid productId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var lines = await db.StockMovementLines.AsNoTracking().Where(l => l.ProductId == productId).ToListAsync(Ct);
        var quants = await db.StockQuants.AsNoTracking().Where(q => q.ProductId == productId).ToListAsync(Ct);
        var ledger = new Dictionary<(Guid Bin, Guid Batch, Guid Condition, DocumentKind Kind, Guid Document), decimal>();
        foreach (var line in lines)
        {
            if (line.ToBinId is { } to)
            {
                var key = (to, line.BatchId, line.ToConditionId!.Value, line.ToDocumentKind, line.ToDocumentId);
                ledger[key] = ledger.GetValueOrDefault(key) + line.Quantity;
            }

            if (line.FromBinId is { } from)
            {
                var key = (from, line.BatchId, line.FromConditionId!.Value, line.FromDocumentKind, line.FromDocumentId);
                ledger[key] = ledger.GetValueOrDefault(key) - line.Quantity;
            }
        }

        var problems = new List<string>();
        foreach (var quant in quants)
        {
            var key = (quant.BinId, quant.BatchId, quant.ConditionId, quant.DocumentKind, quant.DocumentId);
            if (ledger.GetValueOrDefault(key) != quant.Quantity || quant.Quantity < 0)
            {
                problems.Add($"{key}: ledger {ledger.GetValueOrDefault(key)}, balance {quant.Quantity}");
            }

            ledger.Remove(key);
        }

        problems.AddRange(ledger.Where(e => e.Value != 0).Select(e => $"{e.Key}: ledger {e.Value}, no balance row"));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    public async Task<int> MovementCountAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements.CountAsync(Ct);
    }
}

/// <summary>
/// Starts work together: every runner waits at an async barrier until all of them have arrived, then they go at once.
/// No sleeps and no blocked pool threads, so a race test does not depend on timing.
/// </summary>
internal static class StartLine
{
    public static async Task<T[]> RunAsync<T>(int count, Func<int, Task<T>> work)
    {
        var arrived = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runners = Enumerable.Range(0, count).Select(i => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref arrived) == count)
            {
                gate.SetResult();
            }

            await gate.Task;
            return await work(i);
        }));
        return await Task.WhenAll(runners);
    }
}

/// <summary>Runs a service call as a signed-in user would: a request whose principal names the user (the test channel is Bilgisayar).</summary>
internal static class AsUser
{
    public static async Task<T> RunAsync<T>(OtomasyonApiFactory factory, Guid userId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        var identity = new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString())], "Test");
        accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(identity),
            RequestServices = scope.ServiceProvider,
        };
        try
        {
            return await work(scope.ServiceProvider);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
