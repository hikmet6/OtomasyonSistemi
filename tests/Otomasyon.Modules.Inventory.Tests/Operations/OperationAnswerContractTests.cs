using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>
/// Issue 11, acceptance 3: no answer of a stock operation or a reservation carries a price or a cost, at any depth, so a
/// user without the price or cost permission never receives one. The last sale price is its own read behind Price.View.
/// </summary>
public sealed class OperationAnswerContractTests
{
    public static TheoryData<Type> Answers =>
    [
        typeof(StockOperationResult), typeof(ReservationOperationResult), typeof(ReservationDetail), typeof(ReservationList),
        typeof(ReservationSummary), typeof(PickSuggestionInfo), typeof(ProductStockForm), typeof(StockReasonInfo),
    ];

    [Theory]
    [MemberData(nameof(Answers))]
    public void An_answer_has_no_price_or_cost_member(Type answer)
    {
        var found = Members(answer, []).Where(name => name.Contains("Price", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Currency", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Empty(found);
    }

    private static IEnumerable<string> Members(Type type, HashSet<Type> seen)
    {
        if (!seen.Add(type) || type.Namespace != typeof(StockOperationResult).Namespace)
        {
            yield break;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            yield return $"{type.Name}.{property.Name}";
            var inner = property.PropertyType.IsGenericType ? property.PropertyType.GetGenericArguments() : [property.PropertyType];
            foreach (var name in inner.SelectMany(t => Members(t, seen)))
            {
                yield return name;
            }
        }
    }
}
