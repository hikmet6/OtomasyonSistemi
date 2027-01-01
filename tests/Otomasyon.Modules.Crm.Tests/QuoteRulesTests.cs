using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Crm.Quotes;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class QuoteRulesTests
{
    private static readonly Guid Unit = new("11111111-1111-1111-1111-111111111111");
    private static readonly SaveQuoteLine Line = new(null, "Rulman 6205", 2, Unit, "TRY", 20, ListPrice: 100, DiscountPercent: 10, NetPrice: 90);
    private static readonly SaveQuoteAlternative Other = new(null, "Rulman 6205 C3", "EUR", 20, NetPrice: 3);
    private static readonly SaveQuoteRequest Good =
        new(new("22222222-2222-2222-2222-222222222222"), new(2027, 1, 1), new(2027, 1, 16), [Line, Line with { Alternatives = [Other] }]);

    [Fact]
    public void The_number_has_six_digits_and_grows_past_them() =>
        Assert.Equal(["TK-000001", "TK-1234567"], new[] { QuoteRules.CodeFor(1), QuoteRules.CodeFor(1_234_567) });

    [Fact]
    public void A_form_is_kept_trimmed_and_an_empty_text_is_null()
    {
        var (clean, problem) = QuoteRules.Check(Good with
        {
            Subject = " Yıllık bakım ",
            Notes = "  ",
            Lines = [Line with { Description = " A ", Code = " ", Alternatives = [Other with { Description = " B " }] }],
        });

        Assert.Null(problem);
        Assert.Equal(("Yıllık bakım", null), (clean!.Subject, clean.Notes));
        Assert.Equal(("A", null, "B"), (clean.Lines![0].Description, clean.Lines[0].Code, clean.Lines[0].Alternatives![0].Description));
    }

    [Fact]
    public void A_draft_may_have_no_lines_and_no_prices()
    {
        Assert.Null(QuoteRules.Check(Good with { Lines = null }).Problem);
        Assert.Null(QuoteRules.Check(Good with { Lines = [Line with { ListPrice = null, DiscountPercent = null, NetPrice = null }] }).Problem);
    }

    public static TheoryData<string, SaveQuoteRequest> Wrong { get; } = new()
    {
        { "quoteDate", Good with { QuoteDate = default } },
        { "validUntil", Good with { ValidUntil = new(2101, 1, 1) } },
        { "validUntil", Good with { ValidUntil = new(2026, 12, 31) } },
        { "subject", Good with { Subject = new('a', QuoteLimits.Subject + 1) } },
        { "paymentTerms", Good with { PaymentTerms = new('a', QuoteLimits.Terms + 1) } },
        { "deliveryTerms", Good with { DeliveryTerms = new('a', QuoteLimits.Terms + 1) } },
        { "notes", Good with { Notes = new('a', QuoteLimits.Notes + 1) } },
        { "internalNote", Good with { InternalNote = new('a', QuoteLimits.Notes + 1) } },
        { "infoRateUsd", Good with { InfoRateUsd = 0 } },
        { "infoRateEur", Good with { InfoRateEur = 1_000_000 } },
        { "lines[1].quantity", Second(Line with { Quantity = 0 }) },
        { "lines[1].quantity", Second(Line with { Quantity = 1.0005m }) },
        { "lines[1].quantity", Second(Line with { Quantity = 1_000_000_000 }) },
        { "lines[1].description", Second(Line with { Description = null! }) },
        { "lines[1].code", Second(Line with { Code = new('a', QuoteLimits.Code + 1) }) },
        { "lines[1].brandName", Second(Line with { BrandName = new('a', QuoteLimits.Name + 1) }) },
        { "lines[1].deliveryNote", Second(Line with { DeliveryNote = new('a', QuoteLimits.DeliveryNote + 1) }) },
        { "lines[1].currency", Second(Line with { Currency = "GBP" }) },
        { "lines[1].currency", Second(Line with { Currency = null! }) },
        { "lines[1].vatRate", Second(Line with { VatRate = 100.01m }) },
        { "lines[1].vatRate", Second(Line with { VatRate = 0.001m }) },
        { "lines[1].discountPercent", Second(Line with { NetPrice = 80 }) },
        { "lines[1].netPrice", Second(Line with { NetPrice = 100.01m }) },
        { "lines[1].netPrice", Second(new(null, "Büyük", QuoteMath.MaxQuantity, Unit, "TRY", 20, NetPrice: QuoteMath.MaxPrice)) },
        { "lines[1].alternatives[1].netPrice", Second(Line with { Alternatives = [Other, Other with { NetPrice = -1 }] }) },
        { "lines[1].alternatives[1].description", Second(Line with { Alternatives = [Other, Other with { Description = " " }] }) },

        // Every line fits, and their sum does not.
        { "lines", Good with { Lines = [.. Enumerable.Repeat(new SaveQuoteLine(null, "Büyük", 9_000_000, Unit, "TRY", 20, NetPrice: 900_000_000), 2)] } },
    };

    [Theory]
    [MemberData(nameof(Wrong), DisableDiscoveryEnumeration = true)]
    public void A_form_is_refused_at_the_path_of_the_field(string field, SaveQuoteRequest request) =>
        Assert.Equal(field, QuoteRules.Check(request).Problem?.Field);

    [Fact]
    public void The_lines_are_counted_with_their_alternatives()
    {
        var most = Good with { Lines = [.. Enumerable.Repeat(Line with { Alternatives = [Other] }, QuoteLimits.Lines / 2)] };

        Assert.Null(QuoteRules.CheckShape(most));
        Assert.Equal("lines", QuoteRules.CheckShape(most with { Lines = [.. most.Lines!, Line] })?.Field);
    }

    [Fact]
    public void An_empty_line_and_an_alternative_of_an_alternative_are_refused()
    {
        Assert.Equal("lines", QuoteRules.CheckShape(Good with { Lines = [null!] })?.Field);
        Assert.Equal("lines[0].alternatives", QuoteRules.CheckShape(Good with { Lines = [Line with { Alternatives = [null!] }] })?.Field);
        Assert.Equal(
            "lines[0].alternatives[0].alternatives",
            QuoteRules.CheckShape(Good with { Lines = [Line with { Alternatives = [Other with { Alternatives = [Other] }] }] })?.Field);
    }

    [Fact]
    public void The_digest_is_of_the_whole_form_without_its_key_and_version()
    {
        var hash = Hex(Good);

        Assert.Equal(hash, Hex(Good with { IdempotencyKey = "x", RowVersion = [1] }));
        Assert.Equal(hash, Hex(Good with { Lines = [Line with { NetPrice = 90.00m }, Good.Lines![1]] }));
        SaveQuoteRequest[] others =
        [
            Good with { PartyId = Unit }, Good with { QuoteDate = new(2027, 1, 2) }, Good with { ValidUntil = new(2027, 1, 17) },
            Good with { ContactId = Unit }, Good with { Subject = "a" }, Good with { PaymentTerms = "a" }, Good with { DeliveryTerms = "a" },
            Good with { Notes = "a" }, Good with { InternalNote = "a" }, Good with { ShowDiscount = true }, Good with { InfoRateUsd = 1 }, Good with { InfoRateEur = 1 },
            Good with { Lines = [Line] }, Good with { Lines = [Line with { Alternatives = [Other] }, Line] }, Second(Line),
            Second(Line with { ProductId = Unit }), Second(Line with { Description = "a" }), Second(Line with { Quantity = 3 }),
            Second(Line with { UnitId = Good.PartyId }), Second(Line with { ListPrice = 1 }), Second(Line with { DiscountPercent = 1 }), Second(Line with { NetPrice = 1 }),
            Second(Line with { Currency = "USD" }), Second(Line with { VatRate = 1 }), Second(Line with { DeliveryNote = "a" }), Second(Line with { Code = "a" }),
            Second(Line with { BrandName = "a" }), Second(Line with { Alternatives = [Other with { NetPrice = 4 }] }),
            Second(Line with { DiscountSource = DiscountSource.Manual }), Second(Line with { DiscountSource = DiscountSource.Brand, DiscountSourceText = "Marka: SKF" }),
            Second(Line with { DiscountSource = DiscountSource.Brand, DiscountSourceText = "Marka: FAG" }),
            Second(Line with { Alternatives = [Other with { DiscountSource = DiscountSource.Manual }] }),
            Good with { Lines = [Line with { DiscountSource = DiscountSource.Manual }, Line] },
        ];
        Assert.Equal(others.Length + 1, others.Select(Hex).Append(hash).Distinct().Count());
    }

    /// <summary>The digests are stored: a change of their format would refuse a form that is sent again.</summary>
    [Fact]
    public void The_digest_of_a_form_never_changes() => Assert.StartsWith("6FA87C0C89F5F40AF138F09BC0827F91", Hex(Good), StringComparison.Ordinal);

    /// <summary>A source is a part of the digest only where there is one, so the forms from before it still match.</summary>
    [Fact]
    public void A_line_without_a_source_has_the_digest_it_always_had() =>
        Assert.Equal(Hex(Good), Hex(Good with { Lines = [.. Good.Lines!.Select(l => l with { DiscountSource = DiscountSource.None, DiscountSourceText = null })] }));

    private static SaveQuoteRequest Second(SaveQuoteLine line) => Good with { Lines = [Line, line] };

    private static string Hex(SaveQuoteRequest request) => Convert.ToHexString(QuoteRules.HashOf(request));
}
