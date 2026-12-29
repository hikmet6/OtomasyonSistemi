using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Counts;

/// <summary>
/// What outlives the window "Tam sayımı başlat" (review of 10b): after a lost answer, opened again it sends the same form under the
/// same key, so the server answers with the full count that the first press may have begun.
/// </summary>
public sealed class StartCountRoundForm
{
    public IdempotencyKeyHolder Keys { get; } = new();

    /// <summary>The location and the note of the form that got no answer; null when none waits for one.</summary>
    public (Guid BranchId, string? Note)? Lost { get; set; }
}
