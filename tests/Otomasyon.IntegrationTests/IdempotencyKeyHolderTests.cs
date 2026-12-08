using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The key of a stock form (issue 11): a retry of the same form keeps it, a changed form gets a new one (the API would
/// answer 409 to another body under a used key), and so does the next form after a success. Pure.
/// </summary>
public sealed class IdempotencyKeyHolderTests
{
    private static StockOperationRequest Form(decimal quantity) =>
        new(null, [new OperationLine(Guid.Parse("0197a7b0-0000-7000-8000-000000000001"), quantity)], Guid.Parse("0197a7b0-0000-7000-8000-000000000002"));

    [Fact]
    public void The_same_form_sent_again_keeps_its_key()
    {
        var holder = new IdempotencyKeyHolder();

        var first = holder.KeyFor(Form(3));
        var again = holder.KeyFor(Form(3));

        Assert.Equal(first, again);
        Assert.InRange(first.Length, 1, 64);
    }

    [Fact]
    public void A_changed_form_gets_a_new_key_and_changing_it_back_does_not_bring_the_old_one()
    {
        var holder = new IdempotencyKeyHolder();

        var three = holder.KeyFor(Form(3));
        var four = holder.KeyFor(Form(4));
        var threeAgain = holder.KeyFor(Form(3));

        Assert.NotEqual(three, four);
        Assert.NotEqual(three, threeAgain);
        Assert.NotEqual(four, threeAgain);
    }

    [Fact]
    public void After_a_success_the_same_looking_form_is_another_operation()
    {
        var holder = new IdempotencyKeyHolder();
        var written = holder.KeyFor(Form(3));

        holder.Succeeded();
        var next = holder.KeyFor(Form(3));

        Assert.NotEqual(written, next);
        Assert.Equal(next, holder.KeyFor(Form(3)));
    }
}
