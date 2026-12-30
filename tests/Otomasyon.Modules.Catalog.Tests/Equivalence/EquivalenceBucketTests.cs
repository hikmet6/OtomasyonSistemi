using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>The one bucket a card's sales are counted in (T2-11): its group, else its equivalence key under its root, else itself.</summary>
public sealed class EquivalenceBucketTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static readonly Guid Group = Guid.NewGuid();

    private static readonly Guid Root = Guid.NewGuid();

    [Fact]
    public void Bucket_prefers_group_then_parsed_key_then_card()
    {
        const string key = "6004|MUHUR-2";
        var card = new EquivalenceBucket(EquivalenceBucketKind.Card, $"P:{Product}");

        Assert.Equal(new(EquivalenceBucketKind.Group, $"G:{Group}"), EquivalenceBucket.Of(Product, Group, ParseStatus.Parsed, key, Root));
        Assert.Equal(new(EquivalenceBucketKind.Group, $"G:{Group}"), EquivalenceBucket.Of(Product, Group, ParseStatus.Manual, null, Root));
        Assert.Equal(new(EquivalenceBucketKind.Key, $"K:{Root}:{key}"), EquivalenceBucket.Of(Product, null, ParseStatus.Parsed, key, Root));
        Assert.NotEqual(
            EquivalenceBucket.Of(Product, null, ParseStatus.Parsed, key, Root), EquivalenceBucket.Of(Product, null, ParseStatus.Parsed, key, Guid.NewGuid()));
        Assert.Equal(card, EquivalenceBucket.Of(Product, null, ParseStatus.Ambiguous, key, Root));
        Assert.Equal(card, EquivalenceBucket.Of(Product, null, ParseStatus.Pending, key, Root));
        Assert.Equal(card, EquivalenceBucket.Of(Product, null, ParseStatus.Parsed, null, Root));
        Assert.Equal(card, EquivalenceBucket.Of(Product, null, ParseStatus.Parsed, key, null));
        Assert.Equal(card, EquivalenceBucket.Of(Product, null, ParseStatus.Manual, null, null));
    }

    [Theory]
    [InlineData("6004", new[] { "MUHUR-2" }, "6004 · MUHUR-2")]
    [InlineData("6204", new[] { "KAPAK-2", "C3" }, "6204 · C3+KAPAK-2")]
    [InlineData("6004", new string[0], "6004")]
    public void A_key_is_shown_as_its_base_code_and_classes(string canonicalBase, string[] classes, string label) =>
        Assert.Equal(label, EquivalenceBucket.KeyLabel(EquivalenceKeyBuilder.Build(canonicalBase, classes)));
}
