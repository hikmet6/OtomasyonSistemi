using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.Modules.Inventory.Tests.Counts;

/// <summary>The count's id from its key, its code, and which step each status allows (issue 12).</summary>
public sealed class CountRulesTests
{
    private static readonly Guid Company = Guid.Parse("0197a000-0000-7000-8000-000000000001");

    [Fact]
    public void The_same_key_of_the_same_company_gives_the_same_count_and_anything_else_another()
    {
        var id = CountRules.IdFor(Company, "form-1");

        Assert.Equal(id, CountRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, CountRules.IdFor(Company, "form-2"));
        Assert.NotEqual(id, CountRules.IdFor(Guid.Parse("0197a000-0000-7000-8000-000000000002"), "form-1"));
        Assert.NotEqual(Guid.Empty, id);
        Assert.NotEqual(id, Otomasyon.Modules.Inventory.Operations.ReservationRules.IdFor(Company, "form-1"));
    }

    [Theory]
    [InlineData(1L, "SAY-000001")]
    [InlineData(42L, "SAY-000042")]
    [InlineData(1234567L, "SAY-1234567")]
    public void A_count_code_is_SAY_and_six_digits(long number, string code) => Assert.Equal(code, CountRules.CodeFor(number));

    public static TheoryData<CountStatus, bool, bool, bool, bool, bool> Steps => new()
    {
        // status, open, lines and submit, return, approve, cancel
        { CountStatus.Counting, true, true, false, false, true },
        { CountStatus.PendingApproval, true, false, true, true, true },
        { CountStatus.Approved, false, false, false, false, false },
        { CountStatus.Cancelled, false, false, false, false, false },
    };

    [Theory]
    [MemberData(nameof(Steps))]
    public void Each_status_allows_its_own_steps(CountStatus status, bool open, bool counting, bool sendBack, bool approve, bool cancel)
    {
        Assert.Equal(open, CountRules.IsOpen(status));
        Assert.Equal(counting, CountRules.CanEditLines(status));
        Assert.Equal(counting, CountRules.CanSubmit(status));
        Assert.Equal(sendBack, CountRules.CanReturn(status));
        Assert.Equal(approve, CountRules.CanApprove(status));
        Assert.Equal(cancel, CountRules.CanCancel(status));
    }

    [Fact]
    public void An_open_count_is_stale_after_its_hours_and_a_closed_one_never()
    {
        var start = new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal(24, CountLimits.StaleHours);
        Assert.False(CountRules.IsStale(CountStatus.Counting, start, start.AddHours(24)));
        Assert.True(CountRules.IsStale(CountStatus.Counting, start, start.AddHours(24).AddSeconds(1)));
        Assert.True(CountRules.IsStale(CountStatus.PendingApproval, start, start.AddDays(3)));
        Assert.False(CountRules.IsStale(CountStatus.Approved, start, start.AddDays(3)));
        Assert.False(CountRules.IsStale(CountStatus.Cancelled, start, start.AddDays(3)));
        Assert.Equal(start.AddHours(-24), CountRules.StaleBefore(start));
    }

    [Fact]
    public void A_count_holds_at_most_five_hundred_lines() => Assert.Equal(500, CountLimits.MaxLines);

    [Theory]
    [InlineData(CountStatus.Counting, "Sayım yeniden saymaya gönderildi.")]
    [InlineData(CountStatus.PendingApproval, "Sayım bitirildi; onay bekliyor.")]
    [InlineData(CountStatus.Approved, "Sayım onaylandı.")]
    [InlineData(CountStatus.Cancelled, "Sayım iptal edildi.")]
    public void A_step_that_lost_to_another_says_what_the_count_became(CountStatus now, string message) =>
        Assert.Equal(message, CountRules.MovedOnMessage(now));

    /// <summary>Only goods in Hasarlı wait for a decision; in Gelenler goods that are there again had left (review E-M-2).</summary>
    [Theory]
    [InlineData(BinKind.Damaged, true, CountRules.HeldGoodsMessage)]
    [InlineData(BinKind.Damaged, false, CountRules.GoneSinceMessage)]
    [InlineData(BinKind.Incoming, true, CountRules.GoneSinceMessage)]
    [InlineData(BinKind.Incoming, false, CountRules.GoneSinceMessage)]
    public void A_shortage_that_cannot_be_taken_waits_for_a_decision_only_in_Hasarlı(BinKind place, bool stillThere, string message) =>
        Assert.Equal(message, CountRules.ShortOfGoodsMessage(place, stillThere));

    [Fact]
    public void The_lines_full_message_names_the_limit() =>
        Assert.Contains($"en çok {CountLimits.MaxLines} satır", CountRules.LinesFullMessage, StringComparison.Ordinal);
}
