using System.Security.Claims;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Web.Ui.Layout;

/// <summary>
/// The "Excel" menu group (issue 13): shown to whoever may import at least one list. <see cref="ImportKeys"/> is the one
/// list of import keys; the integration tests check that every registered template's key is in it (review 14, I1), so a
/// new template's key cannot be left out of the menu again.
/// </summary>
public static class ExcelMenu
{
    public static IReadOnlyList<string> ImportKeys { get; } =
    [
        CatalogPermissions.ProductsImport, CatalogPermissions.DefinitionsImport, CatalogPermissions.EquivalenceImport,
        CatalogPermissions.EquivalenceExceptionsImport, PartiesPermissions.PartiesImport, InventoryPermissions.BinsImport,
        InventoryPermissions.OpeningStockImport,
    ];

    public static bool CanImport(ClaimsPrincipal user) => ImportKeys.Any(user.HasPermission);
}
