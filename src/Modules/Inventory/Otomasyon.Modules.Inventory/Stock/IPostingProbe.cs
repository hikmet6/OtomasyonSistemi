namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// A test seam inside the posting (issue 12, review 10 M-5): runs after an attempt's plan and its look at the waiting orders (T2-13), and before its bins are
/// share-locked, the window a concurrent count lock can fall into. Production registers none.
/// </summary>
internal interface IPostingProbe
{
    Task AfterPlanAsync(CancellationToken cancellationToken);
}
