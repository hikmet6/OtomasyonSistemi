using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>What the approver of a count reads of a surplus the system has in other places too (T2-10, K13).</summary>
public static class CountElsewhereTexts
{
    /// <summary>Said once under the differences: how a moved box keeps its batch. The other place need not be counted.</summary>
    public const string Help = "Mal yer değiştirdiyse bu sayımı (varsa öbür yerinkini de) iptal edip Raf Taşı yapın, sonra yeniden sayın; parti korunur.";

    /// <summary>"Sistemde ayrıca: AB02 (3), Gelenler (1,5)".</summary>
    public static string Places(IEnumerable<CountElsewhere> places) =>
        $"Sistemde ayrıca: {string.Join(", ", places.Select(p => $"{BinNames.Place(p.BinCode)} ({SearchNames.Number(p.Quantity)})"))}";
}
