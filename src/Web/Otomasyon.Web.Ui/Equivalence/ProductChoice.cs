using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Web.Ui.Equivalence;

/// <summary>A card as a picker shows it: internal code, full code and name.</summary>
public sealed record ProductChoice(Guid Id, string Text)
{
    public static ProductChoice Of(ProductSummary product) => new(product.Id, Describe(product.InternalCode, product.Designation, product.Name));

    public static ProductChoice Of(EquivalentProduct product) => new(product.Id, Describe(product.InternalCode, product.Designation, product.Name));

    public static string Describe(string internalCode, string designation, string name) =>
        name == designation ? $"{internalCode} · {designation}" : $"{internalCode} · {designation} · {name}";
}
