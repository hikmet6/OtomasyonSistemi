using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// The locations the user may work at, as a document's page asks them before it shows its buttons. When they could not be read
/// (null) every location is allowed: the buttons show and the server decides.
/// </summary>
public sealed class OperableBranches(IReadOnlyCollection<Guid>? operable)
{
    public static OperableBranches Of(ApiResult<IReadOnlyList<BinBranchSummary>> read) =>
        new(read.Succeeded ? [.. read.Value!.Where(b => b.CanOperate).Select(b => b.BranchId)] : null);

    public bool Allows(Guid branchId) => operable?.Contains(branchId) != false;
}
