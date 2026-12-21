using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A list screen's live read (issue 17, K12, review 17 platform I-1): it never drops a load or a "Daha fazla" in flight; it
/// waits for it and reads once it is done. A list past its first page gets the bar, and a read overtaken by "Daha fazla"
/// does not fold the list back. Pure.
/// </summary>
public sealed class LiveListReloadTests
{
    private const int PageSize = 100;

    [Fact]
    public void An_untouched_first_page_is_read_again_and_a_longer_list_gets_the_bar()
    {
        var reload = new LiveListReload(PageSize);

        Assert.Equal(LiveReloadStep.Read, reload.Next(busy: false, shown: 100));
        Assert.Equal(LiveReloadStep.ShowBar, reload.Next(busy: false, shown: 101));
        Assert.True(reload.Applies(sameLoad: true, busy: false, shownBefore: 40, shownNow: 40));
    }

    [Fact]
    public void A_signal_during_a_load_or_daha_fazla_waits_for_it_and_reads_once_after()
    {
        var reload = new LiveListReload(PageSize);

        Assert.Equal(LiveReloadStep.Later, reload.Next(busy: true, shown: 100));
        Assert.Equal(LiveReloadStep.Later, reload.Next(busy: true, shown: 100));
        Assert.False(reload.Again(busy: true));

        Assert.True(reload.Again(busy: false));
        Assert.False(reload.Again(busy: false));
    }

    [Fact]
    public void A_read_overtaken_by_daha_fazla_keeps_both_pages_and_asks_again_for_the_bar()
    {
        var reload = new LiveListReload(PageSize);
        Assert.Equal(LiveReloadStep.Read, reload.Next(busy: false, shown: 100));

        // "Daha fazla" brought the second page while the first was read again.
        Assert.False(reload.Applies(sameLoad: true, busy: false, shownBefore: 100, shownNow: 200));
        Assert.True(reload.Again(busy: false));
        Assert.Equal(LiveReloadStep.ShowBar, reload.Next(busy: false, shown: 200));
    }

    [Fact]
    public void A_read_that_lands_while_daha_fazla_is_in_flight_waits_for_it()
    {
        var reload = new LiveListReload(PageSize);

        Assert.False(reload.Applies(sameLoad: true, busy: true, shownBefore: 100, shownNow: 100));
        Assert.False(reload.Again(busy: true));
        Assert.True(reload.Again(busy: false));
    }

    [Fact]
    public void A_read_overtaken_by_a_new_load_is_dropped_and_the_load_reads_for_it()
    {
        var reload = new LiveListReload(PageSize);
        Assert.Equal(LiveReloadStep.Later, reload.Next(busy: true, shown: 0));

        reload.Loading();

        Assert.False(reload.Applies(sameLoad: false, busy: false, shownBefore: 100, shownNow: 100));
        Assert.False(reload.Again(busy: false));
    }
}
