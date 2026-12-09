using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The tables of issue 12 (migration <c>AddCounts</c>): counts, their lines and results, the code sequence, one open count
/// per shelf, and the user names the lists show.
/// </summary>
public sealed class CountStorageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CountSession New(Guid companyId, Guid branchId, Guid binId, string code, CountStatus status = CountStatus.Counting) => new()
    {
        Id = Guid.NewGuid(), CompanyId = companyId, Code = code, BranchId = branchId, BinId = binId, Status = status,
    };

    [Fact]
    public async Task The_migration_adds_the_tables_the_open_count_index_and_an_uncached_sequence()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT t.name AS [Value] FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'inventory'").ToListAsync(Ct);
        var filter = await db.Database.SqlQueryRaw<string>(
            $"SELECT filter_definition AS [Value] FROM sys.indexes WHERE name = '{InventoryDbContext.OpenCountIndex}' AND is_unique = 1").SingleAsync(Ct);
        var cached = await db.Database.SqlQueryRaw<bool>(
            $"SELECT is_cached AS [Value] FROM sys.sequences WHERE name = '{InventoryDbContext.CountCodeSequence}'").SingleAsync(Ct);

        Assert.Contains("CountSessions", tables);
        Assert.Contains("CountLines", tables);
        Assert.Contains("CountResults", tables);
        Assert.Equal("([Status] IN ((1), (2)))", filter.Replace("((1),(2))", "((1), (2))", StringComparison.Ordinal));
        Assert.False(cached);
    }

    [Fact]
    public async Task Sixteen_count_codes_asked_at_once_are_all_different()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var codes = await StartLine.RunAsync(16, async _ =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().NextCountCodeAsync(Ct);
        });

        Assert.Equal(16, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^SAY-[0-9]{6}$", c));
    }

    [Fact]
    public async Task A_code_is_unique_in_a_company_and_a_shelf_has_one_open_count_at_a_time()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var company = Guid.NewGuid();
        var (branch, a01, a02) = (world.Branch.Id, world.Bin("A-01").Id, world.Bin("A-02").Id);

        db.CountSessions.Add(New(company, branch, a01, "SAY-900001"));
        await db.SaveChangesAsync(Ct);

        db.CountSessions.Add(New(company, branch, a02, "SAY-900001"));
        var sameCode = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        db.CountSessions.Add(New(company, branch, a01, "SAY-900002", CountStatus.PendingApproval));
        var secondOpen = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        // A closed count does not stand in the way of the next one.
        await db.CountSessions.Where(c => c.Code == "SAY-900001").ExecuteUpdateAsync(set => set.SetProperty(c => c.Status, CountStatus.Approved), Ct);
        db.CountSessions.Add(New(company, branch, a01, "SAY-900003"));
        db.CountSessions.Add(New(company, branch, a02, "SAY-900004", CountStatus.Cancelled));
        db.CountSessions.Add(New(company, branch, a02, "SAY-900005", CountStatus.Cancelled));
        await db.SaveChangesAsync(Ct);

        Assert.Contains(InventoryDbContext.CountCodeIndex, sameCode.InnerException!.Message, StringComparison.Ordinal);
        Assert.Contains(InventoryDbContext.OpenCountIndex, secondOpen.InnerException!.Message, StringComparison.Ordinal);
        Assert.Equal(4, await db.CountSessions.CountAsync(c => c.CompanyId == company, Ct));
    }

    [Fact]
    public async Task Lines_and_results_keep_their_quantities_and_a_line_quantity_is_more_than_zero()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var count = New(Guid.NewGuid(), world.Branch.Id, world.Bin("A-01").Id, "SAY-910001");
        db.CountSessions.Add(count);
        db.CountLines.Add(new CountLine { Id = Guid.NewGuid(), SessionId = count.Id, ProductId = product.Id, ConditionId = world.Unspecified, Quantity = 2.125m, EnteredQuantity = 2.125m });
        db.CountResults.Add(new CountResult { SessionId = count.Id, ProductId = product.Id, ConditionId = world.Unspecified, SystemQuantity = 3m, CountedQuantity = 2.125m });
        await db.SaveChangesAsync(Ct);

        db.CountLines.Add(new CountLine { Id = Guid.NewGuid(), SessionId = count.Id, ProductId = product.Id, ConditionId = world.Unspecified, Quantity = 0m });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        var line = await db.CountLines.AsNoTracking().SingleAsync(l => l.SessionId == count.Id, Ct);
        var result = await db.CountResults.AsNoTracking().SingleAsync(r => r.SessionId == count.Id, Ct);
        Assert.Equal((2.125m, 3m, 2.125m), (line.Quantity, result.SystemQuantity, result.CountedQuantity));
    }

    [Fact]
    public async Task A_shelf_with_a_count_cannot_be_removed_from_under_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.CountSessions.Add(New(Guid.NewGuid(), world.Branch.Id, world.Bin("A-01").Id, "SAY-920001", CountStatus.Cancelled));
        await db.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Bins.Where(b => b.Id == world.Bin("A-01").Id).ExecuteDeleteAsync(Ct));
    }

    [Fact]
    public async Task The_user_directory_names_the_users_asked_and_leaves_out_the_unknown()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (user, client) = await factory.SignedInWithAsync(admin, "sayan." + Guid.NewGuid().ToString("N")[..8]);
        client.Dispose();
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();

        var found = await users.FindManyAsync([user.Id, user.Id, Guid.NewGuid()], Ct);
        var none = await users.FindManyAsync([], Ct);

        Assert.Equal([user.Id], found.Keys);
        Assert.Equal((user.UserName, user.FullName), (found[user.Id].UserName, found[user.Id].FullName));
        Assert.Empty(none);
    }
}
