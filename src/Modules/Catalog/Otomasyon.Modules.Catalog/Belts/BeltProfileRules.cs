using System.Text.RegularExpressions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>Field limits and rules of a belt profile.</summary>
internal static partial class BeltProfileRules
{
    /// <summary>The column length of the code as written; the canonical code is at most <see cref="CanonicalLength"/>.</summary>
    public const int CodeLength = 20;
    public const int CanonicalLength = 10;
    public const int NoteLength = 200;

    /// <summary>The largest width or height that fits the column (precision 6, scale 2).</summary>
    public const decimal MaxDimension = 9_999.99m;

    /// <summary>The largest offset magnitude accepted; the column (precision 7, scale 2) holds more.</summary>
    public const decimal MaxOffset = 9_999.99m;

    /// <summary>Words the parser reads as something else: the length types and the HTD prefix.</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.Ordinal) { "LI", "LW", "LD", "LP", "LA", "HTD" };

    public static readonly ApiProblems.UniqueIndex DuplicateCode =
        new("IX_BeltProfiles_CompanyId_CanonicalCode", "code", "Bu kodla bir kayış profili zaten var.");

    [GeneratedRegex(@"^(?=.*[A-Z])[A-Z0-9]+$", RegexOptions.CultureInvariant)]
    public static partial Regex CanonicalFormat();

    public static bool IsVBelt(BeltKind kind) => kind is BeltKind.Classic or BeltKind.Narrow;

    /// <summary>Whether a size query with this top width means the profile: only classic and narrow profiles are found by size.</summary>
    public static bool HasTopWidth(BeltProfileInfo profile, decimal topWidthMm) => IsVBelt(profile.Kind) && profile.TopWidthMm == topWidthMm;

    /// <summary>The other profile of a pair <paramref name="id"/> is in.</summary>
    public static Guid Other(BeltProfileEquivalence pair, Guid id) => pair.ProfileAId == id ? pair.ProfileBId : pair.ProfileAId;
}
