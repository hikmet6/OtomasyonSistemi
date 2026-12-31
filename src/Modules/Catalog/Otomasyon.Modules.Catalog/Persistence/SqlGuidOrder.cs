using System.Data.SqlTypes;

namespace Otomasyon.Modules.Catalog.Persistence;

/// <summary>The id order of the pair tables (card exceptions, belt profile equivalences), which keep each pair once.</summary>
internal static class SqlGuidOrder
{
    /// <summary>The pair in the order the check constraint wants: SQL Server's uniqueidentifier order, not <see cref="Guid.CompareTo(Guid)"/>.</summary>
    public static (Guid Low, Guid High) Ordered(Guid x, Guid y) => new SqlGuid(x).CompareTo(new SqlGuid(y)) < 0 ? (x, y) : (y, x);
}
