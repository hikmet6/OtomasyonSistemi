using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The count is blind (issue 12): nothing the counter's side reads carries the system's quantity, a difference, the review
/// stamp, or a price or cost. Only the approver's review and the difference report do. Checked on the types themselves,
/// like the operation answers of issue 11, so a field added later cannot leak it.
/// </summary>
public sealed class CountAnswerContractTests
{
    private static readonly Type[] CounterSide =
    [
        typeof(StartCountRequest), typeof(CountLineInput), typeof(AddCountLinesRequest), typeof(ChangeCountLineRequest),
        typeof(CountLineInfo), typeof(CountListItem), typeof(CountList), typeof(CountDetail), typeof(SubmitCountRequest),
        typeof(SubmitCountResult), typeof(UncountedBin), typeof(UncountedBinList), typeof(CountSummary), typeof(CancelCountRequest),
        typeof(CountTaskItem), typeof(CountTaskList),
    ];

    private static readonly string[] Forbidden = ["System", "Expected", "Difference", "Stamp", "Price", "Cost", "Had"];

    private static IEnumerable<(Type Type, PropertyInfo Property)> Reachable(Type root, HashSet<Type> seen)
    {
        if (!seen.Add(root) || root.Namespace?.StartsWith("Otomasyon", StringComparison.Ordinal) != true || root.IsEnum)
        {
            yield break;
        }

        foreach (var property in root.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            yield return (root, property);
            var type = property.PropertyType;
            var inner = type.IsGenericType ? type.GetGenericArguments() : [type];
            foreach (var next in inner.SelectMany(t => Reachable(t, seen)))
            {
                yield return next;
            }
        }
    }

    [Fact]
    public void Nothing_the_counter_reads_or_sends_names_the_system_quantity_a_difference_a_stamp_or_money()
    {
        var seen = new HashSet<Type>();
        var leaks = CounterSide
            .SelectMany(t => Reachable(t, seen))
            .Where(p => Forbidden.Any(f => p.Property.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            .Select(p => $"{p.Type.Name}.{p.Property.Name}")
            .ToList();

        Assert.Empty(leaks);
        Assert.Contains(typeof(CountLineInfo), seen);
        Assert.Contains(typeof(CountListItem), seen);
    }

    /// <summary>A task names the cards that were not found (T2-05, K11), never how many: the counter would count towards the number.</summary>
    [Fact]
    public void A_count_task_carries_no_quantity() =>
        Assert.DoesNotContain(typeof(CountTaskItem).GetProperties(), p => (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) == typeof(decimal));

    [Fact]
    public void The_approvers_review_does_carry_them_so_the_check_above_would_see_a_leak()
    {
        var names = typeof(CountReview).GetProperties().Select(p => p.Name)
            .Concat(typeof(CountReviewRow).GetProperties().Select(p => p.Name)).ToList();

        Assert.Contains("Stamp", names);
        Assert.Contains("System", names);
        Assert.Contains("Difference", names);
    }
}
