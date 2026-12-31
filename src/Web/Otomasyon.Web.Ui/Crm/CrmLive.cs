using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Crm;

public static class CrmLive
{
    /// <summary>Whether the signal is about this company; one that names none (merged, or after a reconnect) may be.</summary>
    public static bool Concerns(LiveSignal signal, Guid partyId) => signal.Wide || signal.DocumentId is null || signal.DocumentId == partyId;
}
