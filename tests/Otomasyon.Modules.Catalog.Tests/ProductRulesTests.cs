namespace Otomasyon.Modules.Catalog.Tests;

public sealed class ProductRulesTests
{
    /// <summary>
    /// The ids of the cards made so far: another format would make a second card of a form sent again across an update of the program.
    /// The expected value is the SHA-256 of "product:", the company's id, ":" and the key, worked out outside this code.
    /// </summary>
    [Fact]
    public void The_id_a_key_gives_a_card_never_changes() =>
        Assert.Equal(
            Guid.Parse("d6e2a8a8-3cbd-b8fd-e3ee-cdb0215dfed8"),
            ProductRules.IdOf(Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"), "0123456789abcdef0123456789abcdef"));
}
