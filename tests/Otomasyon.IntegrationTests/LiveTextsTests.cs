using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The words of live updates (issue 17, K15, K16): Turkish, and the cut mark only after eight quiet seconds.</summary>
public sealed class LiveTextsTests
{
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(LiveConnectionState.Disconnected)]
    [InlineData(LiveConnectionState.Connecting)]
    [InlineData(LiveConnectionState.Reconnecting)]
    public void A_connection_that_is_not_up_says_so_in_turkish(LiveConnectionState state) =>
        Assert.Equal("Canlı güncelleme kesildi; yeniden bağlanılıyor. Veriler Yenile ile okunur.", LiveTexts.StatusText(state));

    [Fact]
    public void A_connection_that_is_up_says_nothing()
    {
        Assert.Null(LiveTexts.StatusText(LiveConnectionState.Connected));
        Assert.False(LiveTexts.ShowsSince(LiveConnectionState.Connected, Since, Since.AddHours(1)));
    }

    [Fact]
    public void The_cut_mark_shows_after_eight_seconds_so_a_start_or_a_short_cut_does_not_flicker()
    {
        Assert.False(LiveTexts.ShowsSince(LiveConnectionState.Reconnecting, Since, Since.AddSeconds(7.9)));
        Assert.True(LiveTexts.ShowsSince(LiveConnectionState.Reconnecting, Since, Since.AddSeconds(8)));
        Assert.True(LiveTexts.ShowsSince(LiveConnectionState.Disconnected, Since, Since.AddMinutes(5)));
        Assert.Equal(TimeSpan.FromSeconds(8), LiveTexts.ShowAfter);
    }

    [Fact]
    public void A_mark_drawn_mid_cut_waits_only_for_what_is_left_and_one_already_due_or_up_waits_for_nothing()
    {
        // A LiveStatus made again three seconds into a cut (the phone search closed) shows five seconds later (review 17
        // platform M-4).
        Assert.Equal(TimeSpan.FromSeconds(5), LiveTexts.UntilShown(LiveConnectionState.Reconnecting, Since, Since.AddSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(8), LiveTexts.UntilShown(LiveConnectionState.Disconnected, Since, Since));
        Assert.Null(LiveTexts.UntilShown(LiveConnectionState.Reconnecting, Since, Since.AddSeconds(8)));
        Assert.Null(LiveTexts.UntilShown(LiveConnectionState.Connected, Since, Since));
    }

    [Fact]
    public void The_stale_list_bar_reads_liste_degisti_and_yenile()
    {
        Assert.Equal("Liste değişti", LiveTexts.ListChanged);
        Assert.Equal("Yenile", LiveTexts.Refresh);
        Assert.Equal("Seçili satır başka bir cihazda değişti; kayıt yine sunucuda doğrulanır.", LiveTexts.RowChanged);
    }
}

/// <summary>Whether a signal concerns a screen's filters (issue 17, K12). Pure.</summary>
public sealed class LiveMatchTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Shelf = Guid.NewGuid();

    [Fact]
    public void A_signal_concerns_the_screen_whose_location_product_and_shelf_it_names()
    {
        var signal = new LiveSignal(LiveTopic.Stock, [Product], [Shelf], [Depo]);

        Assert.True(LiveMatch.Concerns(signal));
        Assert.True(LiveMatch.Concerns(signal, Depo, Product, Shelf));
        Assert.False(LiveMatch.Concerns(signal, Magaza));
        Assert.False(LiveMatch.Concerns(signal, productId: Guid.NewGuid()));
        Assert.False(LiveMatch.Concerns(signal, binId: Guid.NewGuid()));
    }

    [Fact]
    public void A_signal_without_a_location_concerns_every_location_and_a_wide_one_every_product_of_its_locations()
    {
        Assert.True(LiveMatch.Concerns(new LiveSignal(LiveTopic.Catalog, [Product], [], []), Magaza, Product));
        var wide = new LiveSignal(LiveTopic.Stock, [], [], [Depo], Wide: true);
        Assert.True(LiveMatch.Concerns(wide, Depo, Guid.NewGuid(), Guid.NewGuid()));
        Assert.False(LiveMatch.Concerns(wide, Magaza));
        Assert.True(LiveMatch.TouchesAny(wide, []));
        Assert.True(LiveMatch.TouchesAny(new LiveSignal(LiveTopic.Stock, [Product], [], []), [Guid.NewGuid(), Product]));
        Assert.False(LiveMatch.TouchesAny(new LiveSignal(LiveTopic.Stock, [Product], [], []), [Guid.NewGuid()]));
    }
}
