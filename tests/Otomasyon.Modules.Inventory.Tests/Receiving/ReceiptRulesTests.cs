using Otomasyon.Modules.Inventory.Receiving;

namespace Otomasyon.Modules.Inventory.Tests.Receiving;

/// <summary>
/// An engine refusal at the control names its posting line; the receipt has its own rows (one receipt line can be two
/// posting lines, Gelenler and Hasarlı, or none): the field is told in receipt rows (review T2-01 engine M-2).
/// </summary>
public sealed class ReceiptRulesTests
{
    [Theory]
    [InlineData("lines[0].productId", "lines[0].productId")]
    [InlineData("lines[1].conditionId", "lines[0].conditionId")]
    [InlineData("lines[2]", "lines[2]")]
    [InlineData("lines[3].quantity", "lines[2].quantity")]
    [InlineData("lines[9].quantity", "lines")]
    [InlineData("version", "version")]
    [InlineData(null, null)]
    public void A_posting_line_field_names_its_receipt_line(string? field, string? expected) =>
        Assert.Equal(expected, ReceiptRules.ReceiptLineField(field, [0, 0, 2, 2]));
}
