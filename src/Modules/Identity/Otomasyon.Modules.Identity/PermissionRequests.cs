using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.Modules.Identity;

/// <summary>Checks a request that hands out permissions; each method returns the first problem as a message, or null.</summary>
internal static class PermissionRequests
{
    public static async Task<string?> ProblemWithRoleGrantsAsync(
        IReadOnlyList<PermissionGrant> grants, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var duplicate = grants.GroupBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        return duplicate is not null
            ? $"'{duplicate.Key}' izni birden fazla kez verilmiş."
            : await ProblemWithKeysAndChannelsAsync(grants.Select(g => (g.Key, g.Channels)), db, cancellationToken);
    }

    /// <summary>A user may hold a Grant and a Deny for the same key, but never on the same channel.</summary>
    public static async Task<string?> ProblemWithUserGrantsAsync(
        IReadOnlyList<UserPermissionGrant> grants, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var duplicate = grants.GroupBy(g => (g.Key, g.Effect)).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            return $"'{duplicate.Key.Key}' izni aynı türde birden fazla kez verilmiş.";
        }

        var overlapping = grants
            .GroupBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() == 2 && (g.First().Channels & g.Last().Channels) != Channels.None);
        return overlapping is not null
            ? $"'{overlapping.Key}' izni aynı kanalda hem verilip hem engellenemez."
            : await ProblemWithKeysAndChannelsAsync(grants.Select(g => (g.Key, g.Channels)), db, cancellationToken);
    }

    private static async Task<string?> ProblemWithKeysAndChannelsAsync(
        IEnumerable<(string Key, Channels Channels)> grants, IdentityModuleDbContext db, CancellationToken cancellationToken)
    {
        var requested = grants.ToList();
        var unknownChannel = requested.FirstOrDefault(g => (g.Channels & ~Channels.All) != Channels.None);
        if (unknownChannel != default)
        {
            return $"'{unknownChannel.Key}' izni için geçersiz kanal: yalnızca Telefon, Bilgisayar ve Masaüstü Uygulaması seçilebilir.";
        }

        var withoutChannel = requested.FirstOrDefault(g => (g.Channels & Channels.All) == Channels.None);
        if (withoutChannel != default)
        {
            return $"'{withoutChannel.Key}' izni için en az bir kanal seçilmeli.";
        }

        var keys = requested.Select(g => g.Key).Distinct(StringComparer.Ordinal).ToList();
        var known = await db.Permissions.Where(p => keys.Contains(p.Key)).Select(p => p.Key).ToListAsync(cancellationToken);
        var unknown = keys.Except(known, StringComparer.Ordinal).FirstOrDefault();
        return unknown is null ? null : $"'{unknown}' izin kataloğunda yok.";
    }
}
