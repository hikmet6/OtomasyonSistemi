using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>What the screens of T2-07 share: their names and the live signals that change what they show.</summary>
public static class ReplenishmentTexts
{
    public const string ReportTitle = "Min Altı / Maks Üstü";

    public const string CodeLabel = "İç kod ya da tam kod içinde";

    /// <summary>What a location has moves with its goods, its orders and its transfers; the levels themselves are the cards'.</summary>
    public static IReadOnlyCollection<LiveTopic> Topics { get; } = [LiveTopic.Stock, LiveTopic.Transfers, LiveTopic.Reservations, LiveTopic.Catalog];

    /// <summary>Whether a signal changes what is shown of these locations; without one every location is. A card is saved for all of them.</summary>
    public static bool Concerns(LiveSignal signal, params Guid?[] branchIds) =>
        signal.Topic == LiveTopic.Catalog || branchIds.Any(id => LiveMatch.Concerns(signal, id));

    public static string Level(decimal? level) => level is { } known ? SearchNames.Number(known) : "—";
}
