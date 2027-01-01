using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>A row of the exceptions: of a brand or of a category. One that was read keeps its name; a new one is chosen from the list.</summary>
public sealed class DiscountRowModel(bool isBrand, Guid? id = null, string? name = null, decimal? percent = null)
{
    public bool IsBrand { get; } = isBrand;

    public bool IsNew { get; } = id is null;

    public string? Name { get; } = name;

    public Guid? Id { get; set; } = id;

    public decimal? Percent { get; set; } = percent;
}

/// <summary>The form of "İskontolar": the general percent and the exceptions, saved as one whole.</summary>
public sealed class DiscountFormModel
{
    private readonly byte[]? version;
    private readonly Dictionary<(DiscountRowModel? Row, string Field), string> errors = [];

    public DiscountFormModel(CustomerDiscountsInfo discounts)
    {
        version = discounts.RowVersion;
        General = OperationTexts.Plain(discounts.GeneralPercent);
        Rows = [.. discounts.Exceptions.Select(e => new DiscountRowModel(e.BrandId is not null, e.BrandId ?? e.CategoryId, e.Name ?? "—", OperationTexts.Plain(e.Percent)))];
    }

    public decimal? General { get; set; }

    public List<DiscountRowModel> Rows { get; }

    public bool IsFull => Rows.Count >= DiscountLimits.Exceptions;

    /// <summary>The message at a box: "generalPercent" of the form, "id" or "percent" of a row.</summary>
    public string? ErrorOf(string field, DiscountRowModel? row = null) => errors.GetValueOrDefault((row, field));

    public void ClearError(string field, DiscountRowModel? row = null) => errors.Remove((row, field));

    /// <summary>What can be seen to be missing or wrong without asking the server; true when there is none.</summary>
    public bool Check()
    {
        errors.Clear();
        if (General is { } general && !QuoteMath.IsPercent(general))
        {
            errors[(null, "generalPercent")] = WrongPercent;
        }

        foreach (var (row, i) in Rows.Select((r, i) => (r, i)))
        {
            if (row.Id is null)
            {
                errors[(row, "id")] = row.IsBrand ? "Marka seçin." : "Kategori seçin.";
            }
            else if (Rows.Take(i).Any(r => r.IsBrand == row.IsBrand && r.Id == row.Id))
            {
                errors[(row, "id")] = row.IsBrand ? "Bu marka için bir istisna zaten var." : "Bu kategori için bir istisna zaten var.";
            }

            if (row.Percent is not { } percent)
            {
                errors[(row, "percent")] = "Oranı yazın; yoksa 0.";
            }
            else if (!QuoteMath.IsPercent(percent))
            {
                errors[(row, "percent")] = WrongPercent;
            }
        }

        return errors.Count == 0;
    }

    public SaveCustomerDiscountsRequest ToRequest() => new(
        OperationTexts.Plain(General),
        [.. Rows.Select(r => new SaveCustomerDiscountException(r.IsBrand ? r.Id : null, r.IsBrand ? null : r.Id, OperationTexts.Plain(r.Percent ?? 0m)))], version);

    /// <summary>Puts each message of a refused save at its box and gives back those no box shows.</summary>
    public IReadOnlyList<string> Place(ApiResult failure)
    {
        errors.Clear();
        if (failure.Fields.Count == 0)
        {
            return failure.Errors;
        }

        List<string> others = [];
        foreach (var (field, messages) in failure.Fields.Where(f => f.Value.Count > 0))
        {
            var row = Rows.Where((_, i) => field.StartsWith($"exceptions[{i}].", StringComparison.Ordinal)).FirstOrDefault();
            if (row is not null)
            {
                errors[(row, field.EndsWith(".percent", StringComparison.Ordinal) ? "percent" : "id")] = messages[0];
            }
            else if (field == "generalPercent")
            {
                errors[(null, field)] = messages[0];
            }
            else
            {
                others.AddRange(messages);
            }
        }

        return others;
    }

    private const string WrongPercent = "0 ile 100 arasında, en çok iki ondalık.";
}
