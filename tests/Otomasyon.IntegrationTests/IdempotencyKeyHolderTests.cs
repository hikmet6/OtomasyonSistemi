using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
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

    /// <summary>Held is the very form that was sent, from its sending until its answer: not one the user changed since, nor one that was refused.</summary>
    [Fact]
    public void A_form_is_held_while_nobody_knows_what_became_of_it()
    {
        var holder = new IdempotencyKeyHolder();
        Assert.False(holder.Holds(Form(3)));

        var key = holder.KeyFor(Form(3));
        Assert.True(holder.Holds(Form(3)));
        Assert.False(holder.Holds(Form(4)));

        holder.Answered(new ApiResult { Errors = ["bağlantı"], NoAnswer = true });
        Assert.True(holder.Holds(Form(3)));
        Assert.Equal(key, holder.KeyFor(Form(3)));

        holder.Answered(new ApiResult { Errors = ["Yeterli stok yok."] });
        Assert.False(holder.Holds(Form(3)));
        Assert.Equal(key, holder.KeyFor(Form(3)));

        holder.Succeeded();
        Assert.False(holder.Holds(Form(3)));
    }

    private static ApiResult Lost => new() { Errors = ["bağlantı"], NoAnswer = true };

    private static ApiResult Refused => new() { Errors = ["Yeterli stok yok."] };

    /// <summary>Sent without an answer it may be written, whatever the form says now; only an answer to the same body settles it.</summary>
    [Fact]
    public void A_lost_answer_counts_until_the_same_body_is_answered()
    {
        var holder = new IdempotencyKeyHolder();
        holder.KeyFor(Form(3));
        Assert.False(holder.Unanswered);
        holder.Answered(Lost);
        Assert.True(holder.Unanswered);
        Assert.False(holder.Holds(Form(4)));

        holder.KeyFor(Form(4));
        holder.Answered(Refused);
        Assert.True(holder.Unanswered);

        // The form as it was has another key by now: what is said to that one settles nothing of the first.
        holder.KeyFor(Form(3));
        holder.Answered(Refused);
        Assert.True(holder.Unanswered);
    }

    [Fact]
    public void A_refusal_under_the_key_whose_answer_was_lost_settles_it()
    {
        var holder = new IdempotencyKeyHolder();
        var key = holder.KeyFor(Form(3));
        holder.Answered(Lost);

        Assert.Equal(key, holder.KeyFor(Form(3)));
        Assert.True(holder.Unanswered);
        holder.Answered(Refused);
        Assert.False(holder.Unanswered);
    }

    [Fact]
    public void Each_lost_body_counts_by_itself()
    {
        var holder = new IdempotencyKeyHolder();
        foreach (var quantity in new[] { 3, 4 })
        {
            holder.KeyFor(Form(quantity));
            holder.Answered(Lost);
        }

        holder.KeyFor(Form(4));
        holder.Answered(Refused);
        Assert.True(holder.Unanswered);
    }

    [Fact]
    public void A_success_settles_every_lost_body()
    {
        var holder = new IdempotencyKeyHolder();
        foreach (var quantity in new[] { 3, 4 })
        {
            holder.KeyFor(Form(quantity));
            holder.Answered(Lost);
        }

        Assert.True(holder.Unanswered);
        holder.KeyFor(Form(5));
        holder.Answered(ApiResult.Ok);
        holder.Succeeded();
        Assert.False(holder.Unanswered);
    }

    /// <summary>Asking whether a form carries the user's confirmation neither gives nor takes it.</summary>
    [Fact]
    public void Asking_for_the_confirmation_changes_nothing()
    {
        var past = new AllocationOverride();
        past.Refused(Form(3), new ApiResult { Errors = ["tahsisli"], Orders = [new AllocatedOrder(Guid.NewGuid(), "MS-000001", 5)] });
        Assert.False(past.Carries(Form(3)));
        Assert.True(past.For(Form(3), pressed: true));

        Assert.False(past.Carries(Form(4)));
        Assert.True(past.Carries(Form(3)));
        Assert.True(past.For(Form(3), pressed: false));
    }
}
