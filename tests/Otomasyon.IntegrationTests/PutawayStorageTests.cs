using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The tables of T2-02 (migration <c>AddPutaway</c>): the lists, their lines, the code sequence, the batch source index.</summary>
public sealed class PutawayStorageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<List<string>> ColumnsAsync(InventoryDbContext db, string index) =>
        await db.Database.SqlQuery<string>(
            $"""
            SELECT c.name AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.name = {index} ORDER BY ic.is_included_column, ic.key_ordinal, c.name
            """).ToListAsync(Ct);

    [Fact]
    public async Task The_migration_adds_the_lists_their_unique_keys_and_an_uncached_code_sequence()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT t.name AS [Value] FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'inventory'").ToListAsync(Ct);
        var unique = await db.Database.SqlQueryRaw<string>(
            "SELECT name AS [Value] FROM sys.indexes WHERE is_unique = 1 AND name LIKE 'IX_Putaway%'").ToListAsync(Ct);
        var cached = await db.Database.SqlQueryRaw<bool>(
            $"SELECT is_cached AS [Value] FROM sys.sequences WHERE name = '{PutawayModel.CodeSequence}'").SingleAsync(Ct);

        Assert.Contains("PutawayLists", tables);
        Assert.Contains("PutawayListLines", tables);
        Assert.Equal([PutawayModel.LineKeyIndex, PutawayModel.CodeIndex], unique.Order(StringComparer.Ordinal));
        Assert.Equal(["CompanyId", "Code"], await ColumnsAsync(db, PutawayModel.CodeIndex));
        Assert.Equal(["ListId", "ProductId", "ConditionId"], await ColumnsAsync(db, PutawayModel.LineKeyIndex));
        Assert.False(cached);
        Assert.Equal("RL-", (await db.NextPutawayCodeAsync(Ct))[..3]);
    }

    [Fact]
    public async Task Batches_are_found_by_the_document_they_came_with()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var filter = await db.Database.SqlQueryRaw<string>(
            $"SELECT filter_definition AS [Value] FROM sys.indexes WHERE name = '{PutawayModel.BatchSourceIndex}'").SingleAsync(Ct);

        Assert.Equal("([SourceDocumentKind]<>(0))", filter);
        Assert.Equal(["SourceDocumentKind", "SourceDocumentId"], await ColumnsAsync(db, PutawayModel.BatchSourceIndex));
    }
}
