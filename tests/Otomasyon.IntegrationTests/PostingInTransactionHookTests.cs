using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The posting's in-transaction step (issue 12, generalizing ADR 0009's document header): it runs just before the
/// movement in the same transaction, on every attempt, and stands or falls with it: a refusal of the engine, a refusal of
/// the step itself, an exception and a cancelled request leave neither behind; a replay of the key does not run it again.
/// </summary>
public sealed class PostingInTransactionHookTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A step that writes a note on the bin, so a test sees whether it stayed.</summary>
    private static PostingDocumentHeader Noting(Guid binId, string note, Func<Task<PostingFailure?>>? after = null, Action? ran = null) =>
        new(async (db, ct) =>
        {
            ran?.Invoke();
            await db.Bins.Where(b => b.Id == binId).ExecuteUpdateAsync(set => set.SetProperty(b => b.Note, note), ct);
            return after is null ? null : await after();
        });

    private static PostingRequest Receipt(StockWorld world, Guid productId, string key, PostingDocumentHeader step) =>
        new(MovementKind.Receipt, [new PostingLine(productId, 2, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())],
            IdempotencyKey: key, NewDocument: step);

    private async Task<string?> NoteAsync(Guid binId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins.AsNoTracking().Where(b => b.Id == binId).Select(b => b.Note).SingleAsync(Ct);
    }

    [Fact]
    public async Task The_step_is_written_with_the_movement_and_a_replay_does_not_run_it_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var runs = 0;
        var key = StockOperationTestData.NewKey();

        var first = await world.PostedAsync(Receipt(world, product.Id, key, Noting(world.Bin("A-01").Id, "adim", ran: () => runs++)));
        var again = await world.PostedAsync(Receipt(world, product.Id, key, Noting(world.Bin("A-01").Id, "ikinci", ran: () => runs++)));

        Assert.Equal("adim", await NoteAsync(world.Bin("A-01").Id));
        Assert.Equal(1, runs);
        Assert.Equal(first.MovementId, again.MovementId);
        Assert.True(again.AlreadyPosted);
    }

    [Fact]
    public async Task A_step_that_refuses_leaves_nothing_and_answers_its_refusal()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();

        var outcome = await world.PostAsync(Receipt(world, product.Id, StockOperationTestData.NewKey(),
            Noting(world.Bin("A-01").Id, "red", () => Task.FromResult<PostingFailure?>(new PostingFailure(PostingFailureCode.Conflict, "Olmaz.")))));

        Assert.Equal((PostingFailureCode.Conflict, "Olmaz."), (outcome.Failure!.Code, outcome.Failure.Message));
        Assert.Null(await NoteAsync(world.Bin("A-01").Id));
        Assert.Empty(await world.QuantsAsync(product.Id));
        Assert.Empty(await world.LinesAsync(product.Id));
    }

    [Fact]
    public async Task An_engine_refusal_never_runs_the_step()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 1);
        var runs = 0;

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 5, world.Bin("A-01").Id)],
            NewDocument: Noting(world.Bin("A-01").Id, "satis", ran: () => runs++)));

        Assert.Equal(PostingFailureCode.InsufficientStock, outcome.Failure!.Code);
        Assert.Equal(0, runs);
        Assert.Null(await NoteAsync(world.Bin("A-01").Id));
    }

    [Fact]
    public async Task An_exception_or_a_cancelled_request_after_the_step_rolls_it_back_with_the_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.PostAsync(Receipt(world, product.Id, StockOperationTestData.NewKey(),
            Noting(world.Bin("A-01").Id, "hata", () => throw new InvalidOperationException("kopuk")))));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IStockPosting>().PostAsync(
                Receipt(world, product.Id, StockOperationTestData.NewKey(), Noting(world.Bin("A-01").Id, "iptal", () =>
                {
                    cancel.Cancel();
                    return Task.FromResult<PostingFailure?>(null);
                })),
                world.Actor,
                cancel.Token);
        });

        Assert.Null(await NoteAsync(world.Bin("A-01").Id));
        Assert.Empty(await world.QuantsAsync(product.Id));
        Assert.Empty(await world.LinesAsync(product.Id));
    }
}
