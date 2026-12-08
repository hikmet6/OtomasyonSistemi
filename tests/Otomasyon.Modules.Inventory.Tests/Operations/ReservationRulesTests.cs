using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>The reservation's id, last day and extension (issue 11).</summary>
public sealed class ReservationRulesTests
{
    private static readonly Guid Company = Guid.Parse("0197a000-0000-7000-8000-000000000001");

    [Fact]
    public void The_same_key_of_the_same_company_gives_the_same_document_and_anything_else_another()
    {
        var id = ReservationRules.IdFor(Company, "form-1");

        Assert.Equal(id, ReservationRules.IdFor(Company, "form-1"));
        Assert.NotEqual(id, ReservationRules.IdFor(Company, "form-2"));
        Assert.NotEqual(id, ReservationRules.IdFor(Guid.Parse("0197a000-0000-7000-8000-000000000002"), "form-1"));
        Assert.NotEqual(Guid.Empty, id);
    }

    [Theory]
    [InlineData("2026-12-08T20:59:59Z", "2026-12-08", "2026-12-15")]
    [InlineData("2026-12-08T21:00:00Z", "2026-12-09", "2026-12-16")]
    [InlineData("2026-12-31T21:30:00Z", "2027-01-01", "2027-01-08")]
    public void The_default_last_day_is_seven_days_after_today_in_Istanbul(string utc, string today, string expiry)
    {
        var day = IstanbulDate.Of(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), day);
        Assert.Equal(DateOnly.Parse(expiry, System.Globalization.CultureInfo.InvariantCulture), ReservationRules.DefaultExpiry(day));
        Assert.Equal(7, ReservationRules.DefaultDays);
    }

    [Fact]
    public void A_last_day_in_the_past_is_refused_and_today_is_fine()
    {
        var today = new DateOnly(2026, 12, 8);

        Assert.Equal(ReservationRules.PastMessage, ReservationRules.CheckExpiry(today.AddDays(-1), today, mayExtend: false));
        Assert.Null(ReservationRules.CheckExpiry(today, today, mayExtend: false));
        Assert.Null(ReservationRules.CheckExpiry(today.AddDays(30), today, mayExtend: true));
    }

    [Fact]
    public void Past_the_default_week_a_reservation_needs_the_right_to_extend_and_never_runs_past_a_year()
    {
        var today = new DateOnly(2026, 12, 8);

        Assert.Null(ReservationRules.CheckExpiry(today.AddDays(ReservationRules.DefaultDays), today, mayExtend: false));
        Assert.Equal(ReservationRules.LongerNeedsExtendMessage, ReservationRules.CheckExpiry(today.AddDays(ReservationRules.DefaultDays + 1), today, mayExtend: false));
        Assert.Null(ReservationRules.CheckExpiry(today.AddDays(ReservationRules.MaxDays), today, mayExtend: true));
        Assert.Equal(ReservationRules.TooFarMessage, ReservationRules.CheckExpiry(today.AddDays(ReservationRules.MaxDays + 1), today, mayExtend: true));
        Assert.Equal(today.AddDays(7), ReservationRules.LatestExpiry(today, mayExtend: false));
        Assert.Equal(today.AddDays(365), ReservationRules.LatestExpiry(today, mayExtend: true));
    }

    [Fact]
    public void A_reservation_holds_through_its_last_day_and_is_expired_the_day_after()
    {
        var last = new DateOnly(2026, 12, 15);

        Assert.False(ReservationRules.IsExpired(last, last));
        Assert.True(ReservationRules.IsExpired(last, last.AddDays(1)));
        Assert.Equal(0, ReservationRules.DaysOver(last, last));
        Assert.Equal(3, ReservationRules.DaysOver(last, last.AddDays(3)));
    }

    [Fact]
    public void An_extension_only_moves_the_last_day_forward_and_not_into_the_past()
    {
        var today = new DateOnly(2026, 12, 8);
        var current = new DateOnly(2026, 12, 10);
        var expired = new DateOnly(2026, 12, 1);

        Assert.Null(ReservationRules.CheckExtension(current, current.AddDays(1), today));
        Assert.Equal(ReservationRules.ExtendMessage, ReservationRules.CheckExtension(current, current, today));
        Assert.Equal(ReservationRules.ExtendMessage, ReservationRules.CheckExtension(current, current.AddDays(-1), today));
        Assert.Equal(ReservationRules.PastMessage, ReservationRules.CheckExtension(expired, today.AddDays(-1), today));
        Assert.Null(ReservationRules.CheckExtension(expired, today, today));
        Assert.Null(ReservationRules.CheckExtension(current, today.AddDays(ReservationRules.MaxDays), today));
        Assert.Equal(ReservationRules.TooFarMessage, ReservationRules.CheckExtension(current, today.AddDays(ReservationRules.MaxDays + 1), today));
    }

    [Fact]
    public void A_code_has_six_digits_after_its_prefix()
    {
        Assert.Equal("AYR-000001", ReservationRules.CodeFor(1));
        Assert.Equal("AYR-123456", ReservationRules.CodeFor(123456));
        Assert.Equal("AYR-1234567", ReservationRules.CodeFor(1234567));
    }
}
