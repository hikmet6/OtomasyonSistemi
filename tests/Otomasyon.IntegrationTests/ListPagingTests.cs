namespace Otomasyon.IntegrationTests;

/// <summary>Every list of the stock documents refuses a page it does not give, at its field and in the same words.</summary>
public sealed class ListPagingTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Theory]
    [InlineData("/counts")]
    [InlineData("/counts/tasks")]
    [InlineData("/counts/differences")]
    [InlineData("/counts/missing")]
    [InlineData("/count-rounds")]
    [InlineData("/distribution-lists")]
    [InlineData("/orders")]
    [InlineData("/orders/outgoing")]
    [InlineData("/delivery-notes")]
    [InlineData("/picking")]
    [InlineData("/picking/lines")]
    [InlineData("/putaway")]
    [InlineData("/putaway/lines")]
    [InlineData("/quotes")]
    [InlineData("/receipts")]
    [InlineData("/receipts/lines")]
    [InlineData("/receipts/discrepancies")]
    [InlineData("/replenishment/levels")]
    [InlineData("/transfers")]
    [InlineData("/transfers/outgoing")]
    public async Task A_page_that_does_not_exist_is_refused_at_its_field(string list)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var (query, field, message) in new[]
        {
            ("skip=-1", "skip", "Atlanacak satır sayısı eksi olamaz."),
            ("take=0", "take", "Bir sayfada 1 ile 200 arası satır istenebilir."),
            ("take=201", "take", "Bir sayfada 1 ile 200 arası satır istenebilir."),
            ("skip=-1&take=0", "skip", "Atlanacak satır sayısı eksi olamaz."),
        })
        {
            using var refused = await admin.GetAsync($"/api{list}?{query}", TestContext.Current.CancellationToken);
            Assert.Equal((field, message), await StockOperationTestData.FieldErrorAsync(refused));
        }
    }
}
