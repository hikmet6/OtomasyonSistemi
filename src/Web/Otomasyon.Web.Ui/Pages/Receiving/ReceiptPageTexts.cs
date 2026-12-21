using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Pages.Receiving;

/// <summary>The words and colours the goods receipt screens share (T2-01).</summary>
public static class ReceiptPageTexts
{
    /// <summary>A count not entered yet: the control cannot be finished while one is shown.</summary>
    public const string NotCounted = "sayılmadı";

    /// <summary>The colour of a receipt's state: waiting amber, a discrepancy red, a pending return blue, closed green.</summary>
    public static Color StateColor(ReceiptStatus status, string stateText) => status switch
    {
        ReceiptStatus.Cancelled => Color.Default,
        ReceiptStatus.AwaitingControl => Color.Warning,
        _ when stateText == ReceiptTexts.HasDiscrepancy => Color.Error,
        _ when stateText == ReceiptTexts.ReturnPending => Color.Info,
        _ when stateText == ReceiptTexts.Closed => Color.Success,
        _ => Color.Primary,
    };

    /// <summary>The colour of a discrepancy's state: undecided red, to be returned blue, settled green, void grey.</summary>
    public static Color DiscrepancyColor(DiscrepancyStatus status) => status switch
    {
        DiscrepancyStatus.Open => Color.Error,
        DiscrepancyStatus.ReturnPending => Color.Info,
        DiscrepancyStatus.Accepted or DiscrepancyStatus.Returned => Color.Success,
        _ => Color.Default,
    };

    /// <summary>What a decision does, in the decision dialog: an accepted excess or damaged part moves stock, a short one does not.</summary>
    public static string AcceptEffect(DiscrepancyType type) => type switch
    {
        DiscrepancyType.Short => "Eksik gelen miktar kabul edilir; stok değişmez.",
        DiscrepancyType.Excess => "Fazla gelen miktar Gelenler alanına geçer ve satılabilir olur.",
        _ => "Hasarlı miktar karar bekleyen yerden Hasarlı alanına geçer (fire ya da rafa geri alma oradan yapılır).",
    };

    /// <summary>What "İade edilecek" does: the goods wait until they are handed to the supplier.</summary>
    public const string ReturnEffect = "Mal tedarikçiye verilene kadar bekler; \"Tedarikçiye verildi\" ile stoktan düşer.";
}

/// <summary>A reversal reason and its note, as <c>ReceiptReasonDialog</c> returns them.</summary>
public sealed record ReasonChoice(Guid ReasonId, string? Note);

/// <summary>A discrepancy decision and its note, as <c>DecisionDialog</c> returns them.</summary>
public sealed record DecisionChoice(DiscrepancyDecision Decision, string? Note);
