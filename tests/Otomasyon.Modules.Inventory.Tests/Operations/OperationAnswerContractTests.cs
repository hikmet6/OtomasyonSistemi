using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>
/// Issue 11, acceptance 3: no answer of a stock operation carries a price or a cost, at any depth, so a user without the
/// price or cost permission never receives one. The last sale price is its own read behind Price.View. The one exception is
/// the price agreed on an order line (T2-03, K3): empty without Price.View, which OrderPermissionTests checks over the API.
/// </summary>
public sealed class OperationAnswerContractTests
{
    public static TheoryData<Type> Answers =>
    [
        typeof(StockOperationResult), typeof(OrderOperationResult), typeof(OrderDetail), typeof(OrderList),
        typeof(OrderSummary), typeof(PickSuggestionInfo), typeof(ProductStockForm), typeof(StockReasonInfo),
        typeof(PickListDetail), typeof(PickListPage), typeof(PickListLinePage), typeof(PickResult), typeof(OutgoingOrderPage),
    ];

    private static readonly string[] AgreedPrice =
    [
        "OrderLine.UnitPrice", "OrderLine.Currency", "OrderLine.PriceUnitId", "OrderLine.PriceUnitName", "OrderLine.PriceUnitFactor",
    ];

    [Theory]
    [MemberData(nameof(Answers))]
    public void An_answer_has_no_price_or_cost_member(Type answer)
    {
        var found = Members(answer, []).Where(name => name.Contains("Price", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Currency", StringComparison.OrdinalIgnoreCase))
            .Except(AgreedPrice).ToList();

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
