using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// Whether a signal concerns what a screen shows (issue 17, K12): its location, product and shelf filters. A signal not
/// tied to a location concerns every location; a wide one every product and shelf (of its locations, when it names them).
/// </summary>
public static class LiveMatch
{
    public static bool Concerns(LiveSignal signal, Guid? branchId = null, Guid? productId = null, Guid? binId = null) =>
        (branchId is not { } branch || signal.BranchIds.Count == 0 || signal.BranchIds.Contains(branch))
        && (productId is not { } product || signal.TouchesProduct(product))
        && (binId is not { } bin || signal.TouchesBin(bin));

    /// <summary>Whether the signal names any of these products (a wide one names them all).</summary>
    public static bool TouchesAny(LiveSignal signal, IEnumerable<Guid> productIds) =>
        signal.Wide || productIds.Any(signal.ProductIds.Contains);
}
