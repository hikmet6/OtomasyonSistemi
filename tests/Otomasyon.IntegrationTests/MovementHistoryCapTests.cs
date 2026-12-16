using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Hareket Geçmişi's capped total (issue 15, K8) in a database of its own: the test writes 10,001 header-only movements
/// that the ledger's trigger keeps for good, so no other test may share the database with them (review 15, M-5).
/// </summary>
public sealed class MovementHistoryCapTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Past_ten_thousand_movements_the_total_is_capped()
    {
        // A location must exist: with none, nobody sees any location and the list is empty.
        var admin = (await StockWorld.CreateAsync(factory, true, "AA01")).Admin;
        var writer = Guid.NewGuid();
        await using (var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO [inventory].[StockMovements] ([Id], [CompanyId], [Kind], [DocumentKind], [DocumentId], [CreatedAt], [CreatedBy]) " +
                "SELECT TOP (10001) NEWID(), NEWID(), 1, 0, '00000000-0000-0000-0000-000000000000', SYSDATETIMEOFFSET(), @writer " +
                "FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b";
            command.Parameters.AddWithValue("@writer", writer);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var capped = await admin.MovementsAsync($"?userId={writer}&take=5");
        var deep = await admin.MovementsAsync($"?userId={writer}&skip=10000&take=5");

        Assert.Equal((10_000, true, 5), (capped.Total, capped.TotalIsCapped, capped.Items.Count));
        Assert.Single(deep.Items);
    }
}
