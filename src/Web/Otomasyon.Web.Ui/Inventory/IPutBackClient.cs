using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// "Rafa geri alınacak" (T2-09) as the screens read it. Goods are put back through the return of their order or transfer
/// (<see cref="IOrdersClient.ReturnAsync"/>, <see cref="ITransfersClient.ReturnAsync"/>).
/// </summary>
public interface IPutBackClient
{
    /// <summary>What the user may put back, at one location or at all they work at.</summary>
    Task<ApiResult<PutBackList>> ListAsync(Guid? branchId);

    Task<ApiResult<PutBackSummary>> GetSummaryAsync(Guid? branchId);
}
