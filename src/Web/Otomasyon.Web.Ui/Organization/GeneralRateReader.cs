using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>
/// The newest general rates for the boxes of one page or window, which has a reader of its own (registered as transient): the first box
/// that takes a rate reads them, the others share the answer. A page that stays open reads again after a while. A failed read suggests
/// nothing and says nothing: the rate can still be typed.
/// </summary>
public sealed class GeneralRateReader(IGeneralRatesClient client, TimeProvider clock)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private IReadOnlyList<GeneralRateInfo> newest = [];
    private Task? reading;
    private DateTimeOffset asked;

    public GeneralRateInfo? Find(string? currency) => newest.FirstOrDefault(r => r.Currency == currency);

    public Task ReadAsync()
    {
        var now = clock.GetUtcNow();
        if (reading is null || now - asked >= Fresh)
        {
            (asked, reading) = (now, LoadAsync());
        }

        return reading;
    }

    private async Task LoadAsync() => newest = (await client.GetNewestAsync()).Value ?? newest;
}
