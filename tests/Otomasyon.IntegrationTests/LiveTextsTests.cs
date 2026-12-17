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
    public void The_stale_list_bar_reads_liste_degisti_and_yenile()
    {
        Assert.Equal("Liste değişti", LiveTexts.ListChanged);
        Assert.Equal("Yenile", LiveTexts.Refresh);
    }
}
