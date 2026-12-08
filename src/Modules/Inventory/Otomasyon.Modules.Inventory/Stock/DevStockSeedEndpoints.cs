using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>What the development stock seed wrote and what it left out (and why).</summary>
public sealed record DevStockSeedResult(IReadOnlyList<string> Written, IReadOnlyList<string> Skipped);

/// <summary>
/// <c>POST /api/dev/stock/seed</c> (issue 08): a little stock at the DEPO1 location of the development database, so the
/// search's stock column and Raf Sorgula can be tried in a browser before the stock entry screens (issue 11) exist.
/// Mapped only in the Development environment and only for an administrator. Every movement carries a fixed
/// idempotency key, so calling it again changes nothing. Opening balances need no supplier; the movements stay in the
/// ledger like any other.
/// </summary>
internal static class DevStockSeedEndpoints
{
    public const string BranchCode = "DEPO1";

    /// <summary>The opening import document every seeded opening balance names.</summary>
    public static readonly Guid SeedDocument = Guid.Parse("00000008-0000-0000-0000-00000000d001");

    /// <summary>The reservation the two reserved pieces are tied to.</summary>
    public static readonly Guid SeedReservation = Guid.Parse("00000008-0000-0000-0000-00000000d002");

    private const string KeyPrefix = "dev-seed-08-";

    /// <summary>
    /// Permissions, as every other endpoint checks, not a role name (review 08 platform N8). Managing bins alone opened the
    /// seed to Şube Sorumlusu too (review 08 fix round R9); it writes stock past the entry screens, so it also needs the
    /// roles permission, which of the starting roles only the administrator holds (whoever manages roles can grant
    /// themselves anything anyway). Both policies must pass.
    /// </summary>
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost("/dev/stock/seed", SeedAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.BinsManage))
            .RequireAuthorization(PermissionPolicy.For(IdentityPermissions.RolesManage));

    private static async Task<IResult> SeedAsync(
        IStockPosting posting,
        IProductCatalog catalog,
        IBranchDirectory branches,
        IBinDirectory bins,
        BinAreaProvisioner areas,
        ICurrentUser user,
        CancellationToken cancellationToken)
    {
        var written = new List<string>();
        var skipped = new List<string>();
        var actor = new PostingActor(user.UserId ?? Guid.Empty);
        var all = await branches.ListAsync(cancellationToken);
        var depot = all.SingleOrDefault(b => b.Code == BranchCode);
        if (depot is null)
        {
            skipped.Add($"{BranchCode} lokasyonu yok; tohum yazılmadı.");
            return Results.Ok(new DevStockSeedResult(written, skipped));
        }

        await areas.EnsureAsync(depot.Id, cancellationToken);
        var place = await bins.ListAsync(depot.Id, cancellationToken: cancellationToken);
        Guid? Bin(string code) => place.SingleOrDefault(b => b.Code == code && b.IsActive && b.Enabled)?.Id;

        var main = await CardAsync("RLM-000001");
        if (main is not null && Bin("AA01") is { } aa01)
        {
            await PostAsync("open-rlm1", $"{Name(main)}: AA01'e 15 açılış", Opening([new(main.Id, 15, To: new StockTarget(aa01))]));
            if (Bin(BinAreas.IncomingCode) is { } incoming)
            {
                await PostAsync("move-rlm1", $"{Name(main)}: AA01'den Gelenler'e 3", new PostingRequest(
                    MovementKind.Move, [new(main.Id, 3, From: new StockSource(BinId: aa01), To: new StockTarget(incoming))]));
            }

            if (Bin(BinAreas.DamagedCode) is { } damaged)
            {
                await PostAsync("damage-rlm1", $"{Name(main)}: AA01'den Hasarlı'ya 1", new PostingRequest(
                    MovementKind.MarkDamaged, [new(main.Id, 1, From: new StockSource(BinId: aa01), To: new StockTarget(damaged))]));
            }

            if (Bin(BinAreas.ReservedCode) is { } reserved)
            {
                var reservation = new DocumentRef(DocumentKind.Reservation, SeedReservation);
                await PostAsync("reserve-rlm1", $"{Name(main)}: AA01'den Ayrılanlar'a 2", new PostingRequest(
                    MovementKind.Reserve, [new(main.Id, 2, From: new StockSource(BinId: aa01), To: new StockTarget(reserved, Document: reservation))]));
            }
            else
            {
                skipped.Add($"{Name(main)}: Ayrılanlar alanı kapalı; ayırma yazılmadı.");
            }
        }
        else
        {
            skipped.Add(main is null ? "RLM-000001 kartı yok." : "DEPO1'de AA01 rafı yok.");
        }

        foreach (var (code, shelves) in new (string Code, (string Bin, decimal Quantity)[] Shelves)[]
        {
            ("6204 2RS", [("AA02", 5), ("AA01", 2)]),
            ("6204-2Z", [("AA03", 4), ("AA01", 1)]),
            ("6806", [("AA04", 6)]),
            ("7206BW", [("AA05", 2)]),
        })
        {
            var card = await CardAsync(code);
            if (card is null)
            {
                skipped.Add($"{code} kartı yok.");
                continue;
            }

            var lines = new List<PostingLine>();
            foreach (var (bin, quantity) in shelves)
            {
                if (Bin(bin) is { } id)
                {
                    lines.Add(new PostingLine(card.Id, quantity, To: new StockTarget(id)));
                }
                else
                {
                    skipped.Add($"{Name(card)}: DEPO1'de {bin} rafı yok.");
                }
            }

            if (lines.Count > 0)
            {
                await PostAsync("open-" + CodeKey(code), $"{Name(card)}: {string.Join(", ", shelves.Select(s => $"{s.Bin}'e {s.Quantity:0}"))} açılış", Opening(lines));
            }
        }

        var other = await OtherShelfAsync();
        var contactless = await CardAsync("6204-2RSL");
        if (contactless is not null && other is { } shelf)
        {
            await PostAsync(
                "other-62042rsl", $"{Name(contactless)}: {shelf.BranchCode} {shelf.Code} rafına 3 açılış", Opening([new(contactless.Id, 3, To: new StockTarget(shelf.Id))]));
        }
        else
        {
            skipped.Add(contactless is null ? "6204-2RSL kartı yok." : "DEPO1 dışında raflı lokasyon yok; 6204-2RSL için başka lokasyon stoğu yazılmadı.");
        }

        return Results.Ok(new DevStockSeedResult(written, skipped));

        async Task PostAsync(string key, string what, PostingRequest request)
        {
            var outcome = await posting.PostAsync(request with { IdempotencyKey = KeyPrefix + key }, actor, cancellationToken);
            if (outcome.Posted is { } posted)
            {
                written.Add(posted.AlreadyPosted ? $"{what} (önceden yazılmıştı)" : what);
            }
            else
            {
                skipped.Add($"{what}: {outcome.Failure!.Message}");
            }
        }

        async Task<ProductInfo?> CardAsync(string code)
        {
            var found = await catalog.FindByCodeAsync(code, cancellationToken);
            return found.FirstOrDefault(p => string.Equals(p.Designation, code, StringComparison.OrdinalIgnoreCase) || p.InternalCode == code)
                ?? found.FirstOrDefault();
        }

        async Task<BinInfo?> OtherShelfAsync()
        {
            foreach (var branch in all.Where(b => b.Id != depot.Id).OrderBy(b => b.Code, StringComparer.Ordinal))
            {
                var shelves = await bins.ListAsync(branch.Id, [BinKind.Shelf], includeInactive: false, cancellationToken);
                if (shelves.FirstOrDefault(b => b.Enabled) is { } first)
                {
                    return first;
                }
            }

            return null;
        }
    }

    private static PostingRequest Opening(IReadOnlyList<PostingLine> lines) =>
        new(MovementKind.OpeningBalance, lines, Document: new DocumentRef(DocumentKind.OpeningImport, SeedDocument));

    private static string Name(ProductInfo card) => $"{card.InternalCode} {card.Designation}";

    private static string CodeKey(string code) => string.Concat(code.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
