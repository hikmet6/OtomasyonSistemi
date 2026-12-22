using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Receiving;

namespace Otomasyon.IntegrationTests;

/// <summary>What the goods receipt forms make of typed counts and of refusals (T2-01). Pure.</summary>
public sealed class ReceiptFormTests
{
    [Theory]
    [InlineData(8, null, 0)]
    [InlineData(0, null, 0)]
    [InlineData(8, 2, 2)]
    [InlineData(null, 2, 2)]
    [InlineData(null, null, null)]
    public void An_empty_damaged_count_is_zero_once_the_sound_goods_are_counted(int? sound, int? damaged, int? expected)
    {
        Assert.Equal((decimal?)expected, ReceiptCounts.Damaged(sound, damaged));
    }

    [Theory]
    [InlineData("version", true)]
    [InlineData("receipt", true)]
    [InlineData("supplierId", false)]
    public void A_refusal_about_a_field_without_a_box_is_shown_by_the_form_itself(string field, bool shown)
    {
        var refusal = new ApiResult { Errors = ["Olmaz."], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = ["Olmaz."] } };

        Assert.Equal(shown ? ["Olmaz."] : [], OperationTexts.OtherErrors(refusal, ["supplierId", "arrivalDate"]));
    }

    [Fact]
    public void A_refusal_without_a_field_is_shown_and_no_refusal_shows_nothing()
    {
        Assert.Equal(["Bağlantı yok."], OperationTexts.OtherErrors(ApiResult.Failed(["Bağlantı yok."]), ["supplierId"]));
        Assert.Empty(OperationTexts.OtherErrors(null, ["supplierId"]));
    }
}
