using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>The small pieces of state the stock screens keep between a tap and its answer (review 11). Pure.</summary>
public sealed class OperationUiStateTests
{
    [Fact]
    public void Only_the_answer_to_the_latest_read_is_used()
    {
        var read = new LatestRead();
        var first = read.Start();
        var second = read.Start();

        // Review 11 I2/M2: the first tap's card (or the old customer's price) arrives after the second tap and is dropped.
        Assert.False(read.IsLatest(first));
        Assert.True(read.IsLatest(second));

        read.Start();
        Assert.False(read.IsLatest(second));
    }

    [Fact]
    public void Delivering_all_sends_what_the_dialog_showed_as_left_and_names_every_line()
    {
        var (bearing, belt) = (Line("6204", remaining: 3), Line("A-42", remaining: 2));
        var rows = new List<DeliverRow> { new(bearing) { Quantity = 1 }, new(belt) { Quantity = null } };

        // Review 11 M6: never "all that is left on the server" (lines = null); a product added meanwhile is not delivered unseen.
        var all = DeliverRow.Lines(rows, all: true, mayPrice: true);
        Assert.Equal([new DeliverLine(bearing.ProductId, 3), new DeliverLine(belt.ProductId, 2)], all);

        var some = DeliverRow.Lines(rows, all: false, mayPrice: true);
        Assert.Equal([new DeliverLine(bearing.ProductId, 1)], some);
    }

    [Fact]
    public void A_price_goes_only_with_a_user_who_may_see_prices_and_a_rate_only_with_a_foreign_currency()
    {
        var (bearing, belt) = (Line("6204", remaining: 3), Line("A-42", remaining: 2));
        var rows = new List<DeliverRow>
        {
            new(bearing) { UnitPrice = 125, Currency = "TRY", Rate = 1 },
            new(belt) { UnitPrice = 10, Currency = "EUR", Rate = 36.5m },
        };

        Assert.Equal(
            [new DeliverLine(bearing.ProductId, 3, 125, "TRY"), new DeliverLine(belt.ProductId, 2, 10, "EUR", 36.5m)],
            DeliverRow.Lines(rows, all: false, mayPrice: true));
        Assert.Equal(
            [new DeliverLine(bearing.ProductId, 3), new DeliverLine(belt.ProductId, 2)],
            DeliverRow.Lines(rows, all: false, mayPrice: false));
    }

    [Fact]
    public void A_line_error_is_matched_to_the_row_the_send_carried_at_that_index()
    {
        var rows = new List<DeliverRow> { new(Line("6204", 3)) { Quantity = 0 }, new(Line("A-42", 2)) };

        // Review 11 N9: "Teslim et" skips the empty row, "Tamamını teslim et" sends every row.
        Assert.Same(rows[1], DeliverRow.Sent(rows, all: false)[0]);
        Assert.Same(rows[1], DeliverRow.Sent(rows, all: true)[1]);
    }

    private static ReservationLine Line(string code, decimal remaining) =>
        new(Guid.NewGuid(), code, code, Guid.NewGuid(), "adet", remaining, 0, 0, remaining, null, null);

    [Fact]
    public void The_date_pickers_count_today_in_Istanbul_whatever_the_devices_zone()
    {
        // Review 11 fix round, R5: 22:30 UTC is already the next day in Istanbul, as the server counts it.
        Assert.Equal(new DateOnly(2026, 12, 9), ReservationDates.Today(new DateTimeOffset(2026, 12, 8, 22, 30, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 8), ReservationDates.Today(new DateTimeOffset(2026, 12, 8, 20, 59, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 8), ReservationDates.Today(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.FromHours(-5)).AddHours(-1)));

        var today = new DateOnly(2026, 12, 8);
        Assert.Equal(today.AddDays(ReservationLimits.DefaultDays), ReservationDates.LatestOpen(today, mayExtend: false));
        Assert.Equal(today.AddDays(ReservationLimits.MaxDays), ReservationDates.LatestOpen(today, mayExtend: true));
    }

    [Fact]
    public void Sure_uzat_suggests_a_day_within_its_own_bounds_or_none_when_a_year_is_already_reached()
    {
        var today = new DateOnly(2026, 12, 8);
        var latest = today.AddDays(ReservationLimits.MaxDays);

        Assert.Equal((today.AddDays(11), latest, today.AddDays(17)), ReservationDates.Extension(today.AddDays(10), today));
        Assert.Equal((today, latest, today.AddDays(7)), ReservationDates.Extension(today.AddDays(-3), today));

        // Review 11 fix round, R4: near the year's end the suggestion stops at the latest day; at the end there is none.
        Assert.Equal((latest.AddDays(-2), latest, latest), ReservationDates.Extension(latest.AddDays(-3), today));
        Assert.Null(ReservationDates.Extension(latest, today));
    }

    [Fact]
    public void A_prefilled_quantity_shows_no_decimals_a_whole_number_unit_cannot_have()
    {
        // Browser check B1: the server sends 3.000 (its decimal(18,3) scale); the Teslim et box read "3,000" for an Adet unit.
        var row = new DeliverRow(Line("6204", remaining: 3.000m));

        Assert.Equal("3", row.Quantity!.Value.ToString(OperationTexts.Turkish));
        Assert.Equal("2,5", OperationTexts.Plain(2.500m).ToString(OperationTexts.Turkish));
        Assert.Equal("1,125", OperationTexts.Plain(1.125m).ToString(OperationTexts.Turkish));
        Assert.Equal("3", 3.000m.ToString(OperationTexts.QuantityFormat, OperationTexts.Turkish));
        Assert.Equal("0,75", 0.750m.ToString(OperationTexts.QuantityFormat, OperationTexts.Turkish));
    }
}
