using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>What a base-code rule needs before it is saved; only the first problem is reported, so the order counts.</summary>
public sealed class BaseCodeRuleCheckTests
{
    private const string Length = "Desen gerekli ve en fazla 20 karakter olabilir.";

    private const string Digits = "İki desende de aynı sayıda # (bir rakam) olmalı ve desenler farklı olmalı (ör. 68## → 618##).";

    private static readonly string LongNote = new('n', 501);

    [Fact]
    public void A_rule_is_normalized_and_its_note_trimmed()
    {
        Assert.Equal(("68##", "618##", "Not", null, null), Check("68 ##", "618-##", " Not "));
        Assert.Equal(("68##", "618##", null, null, null), Check("68##", "618##", "  "));
    }

    [Fact]
    public void The_first_problem_is_reported_in_the_order_from_to_digits_note()
    {
        Assert.Equal(("", "", null, "fromPattern", Length), Check(" ", "", LongNote));
        Assert.Equal(("", "", null, "fromPattern", Length), Check(new string('6', 21), "618##", null));
        Assert.Equal(("", "", null, "toPattern", Length), Check("68##", "", LongNote));
        Assert.Equal(("", "", null, "toPattern", Digits), Check("68#", "618##", LongNote));
        Assert.Equal(("", "", null, "toPattern", Digits), Check("68##", "68##", null));
        Assert.Equal(("", "", null, "note", "Not en fazla 500 karakter olabilir."), Check("68##", "618##", LongNote));
    }

    private static (string From, string To, string? Note, string? Field, string? Message) Check(string from, string to, string? note) =>
        EquivalenceTableRules.Rule(new SaveBaseCodeRuleRequest(Guid.Empty, from, to, note));
}
