using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Qr;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory;

/// <summary>
/// The content of bin labels: the QR text <c>B:&lt;location&gt;:&lt;bin&gt;</c> and the QR code as SVG, drawn on the
/// server so the browser bundle needs no QR library and the desktop app can use the same endpoint. Sheets, copies and
/// printing are the screen's business.
/// </summary>
internal static class BinLabelEndpoints
{
    public const int MaxLabels = 500;

    public const string UnavailableMessage =
        "Seçilen raflardan bazıları artık yok ya da lokasyonlarını görme yetkiniz yok; listeyi yenileyip yeniden seçin.";

    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost("/bins/labels", LabelsAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.BinsPrintLabels));

    private static async Task<IResult> LabelsAsync(
        BinLabelRequest request,
        InventoryDbContext db,
        IBranchDirectory branchDirectory,
        BinAccess access,
        CancellationToken cancellationToken)
    {
        var ids = (request.BinIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            return ApiProblems.Validation("binIds", "Etiket için en az bir raf seçin.");
        }

        if (ids.Count > MaxLabels)
        {
            return ApiProblems.Validation("binIds", $"Bir seferde en fazla {MaxLabels} etiket hazırlanabilir; seçimi bölün.");
        }

        var bins = await db.Bins.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, cancellationToken);

        // A bin at a location the caller may not see answers like one that does not exist (the same 400), so ids
        // cannot be tried out to learn what is stored elsewhere.
        var visible = new HashSet<Guid>();
        foreach (var branchId in bins.Values.Select(b => b.BranchId).Distinct())
        {
            if (await access.CanViewAsync(branchId, cancellationToken))
            {
                visible.Add(branchId);
            }
        }

        if (bins.Count != ids.Count || bins.Values.Any(b => !visible.Contains(b.BranchId)))
        {
            return ApiProblems.Validation("binIds", UnavailableMessage);
        }

        var branches = (await branchDirectory.ListAsync(cancellationToken)).ToDictionary(b => b.Id);

        var labels = new List<BinLabelInfo>(ids.Count);
        foreach (var bin in ids.Select(id => bins[id]))
        {
            var branch = branches[bin.BranchId];
            if (bin.Kind == BinKind.InTransit)
            {
                return ApiProblems.Validation("binIds", "Yoldaki alanı sanaldır (araçtaki mal); etiketi basılmaz.");
            }

            if (bin.Kind == BinKind.Reserved && !branch.HasReservedArea)
            {
                return ApiProblems.Validation("binIds", $"{branch.Code} lokasyonunda Ayrılanlar alanı kapalı; etiketi basılmaz.");
            }

            var payload = BinLabel.Format(branch.Code, bin.Code);
            labels.Add(new BinLabelInfo(bin.Id, branch.Code, branch.Name, bin.Kind, bin.Code, payload, QrSvg.Render(payload)));
        }

        return Results.Ok(labels);
    }
}
