namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>
/// How one counted line splits when the control is finished (T2-01, K5). With D on the document, S counted sound and H
/// counted damaged: the shortage is <c>max(0, D − S − H)</c>; the excess is <c>E = max(0, S + H − D)</c>, of which the sound
/// part held is <c>Es = min(E, S)</c>. <see cref="Incoming"/> (<c>S − Es</c>) goes into Gelenler; <see cref="Held"/>
/// (<c>H + Es</c>) is held in Hasarlı under the receipt. The excess discrepancy is <c>Es</c>: an excess made of damaged goods
/// is already in the damaged discrepancy, so no unit is counted twice.
/// </summary>
internal sealed record ReceiptSplit(decimal Shortage, decimal Excess, decimal Damaged, decimal Incoming, decimal Held)
{
    public static ReceiptSplit Of(decimal document, decimal sound, decimal damaged)
    {
        var shortage = Math.Max(0m, document - sound - damaged);
        var excess = Math.Max(0m, sound + damaged - document);
        var soundExcess = Math.Min(excess, sound);
        return new ReceiptSplit(shortage, soundExcess, damaged, sound - soundExcess, damaged + soundExcess);
    }

    /// <summary>Whether the line leaves a discrepancy: something short, excess or damaged.</summary>
    public bool HasDifference => Shortage > 0 || Excess > 0 || Damaged > 0;
}
