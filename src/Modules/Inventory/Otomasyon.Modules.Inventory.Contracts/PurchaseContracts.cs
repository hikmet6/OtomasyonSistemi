using System.Data.Common;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// What the business has of a product and what its customers wait for, over all locations and in base units, for the purchase
/// suggestion (Alım Önerisi, T2-12). Every quantity is in one of the figures at most: goods for sale are
/// Shelf - Allocated + OnTheWay + Outgoing + PutBack; goods a customer still gets and those in Hasarlı are in none.
/// </summary>
/// <param name="ProductId">The stock card.</param>
/// <param name="Shelf">On shelves and in Gelenler, whatever is allocated of it.</param>
/// <param name="Allocated">
/// What of <paramref name="Shelf"/> open orders still need. Less than Tahsisli of Stok Durumu while a transfer holds goods for an
/// order that was served another way.
/// </param>
/// <param name="OnTheWay">In Yoldaki and not needed by the order it was fetched for, or fetched for none.</param>
/// <param name="Outgoing">Picked for a transfer, in the sender's Gidecekler, on the same terms.</param>
/// <param name="PutBack">In Ayrılanlar or Gidecekler of an order that does not want it any more (Rafa geri alınacak).</param>
/// <param name="Waiting">What open orders want and nothing covers yet: no allocation, no transfer, no goods in their areas.</param>
public sealed record ProductPurchaseStock(
    Guid ProductId, decimal Shelf, decimal Allocated, decimal OnTheWay, decimal Outgoing, decimal PutBack, decimal Waiting);

/// <summary>
/// The stock side of the purchase suggestion, for the Reporting module (ADR 0001). It asks for no permission and ignores the
/// caller's locations; the calling endpoint has a permission of its own.
/// </summary>
public interface IPurchaseStock
{
    /// <summary>
    /// Every product with any of these figures, read in the caller's transaction so that they are of the same moment as what the
    /// caller reads. The transaction and its connection stay the caller's.
    /// </summary>
    Task<IReadOnlyList<ProductPurchaseStock>> ReadAsync(DbTransaction transaction, CancellationToken cancellationToken = default);
}
