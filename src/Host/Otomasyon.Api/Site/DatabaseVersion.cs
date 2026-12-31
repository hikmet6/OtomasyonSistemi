using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Otomasyon.Infrastructure.Persistence;

namespace Otomasyon.Api.Site;

/// <summary>
/// Whether the database is of a newer version than this one (T1-18): after a step back to an old release, which has no way back for
/// the migrations of the new one (ADR 0017) and would write what the new one cannot read.
/// </summary>
internal static class DatabaseVersion
{
    private const string ModulePrefix = "Otomasyon.Modules.";

    /// <summary>What to do about migrations of the database this version does not know, in Turkish; null when it knows them all.</summary>
    public static async Task<string?> ProblemAsync(string connectionString, CancellationToken cancellationToken)
    {
        var unknown = (await DatabaseSettings.AppliedMigrationsAsync(connectionString, cancellationToken))
            .Except(Known(), StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        return unknown.Count == 0
            ? null
            : $"Veritabanı daha yeni bir sürümün; bu sürüm şu güncellemeleri tanımıyor: {string.Join(", ", unknown)}. "
              + "Yeni sürümü yeniden kurun ya da o güncellemeden önce alınan yedeği geri yükleyin.";
    }

    /// <summary>From every module the host is built with, so a new one needs no entry here.</summary>
    private static IEnumerable<string> Known() =>
        typeof(DatabaseVersion).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith(ModulePrefix, StringComparison.Ordinal))
            .SelectMany(a => Assembly.Load(a).GetTypes())
            .Select(t => t.GetCustomAttribute<MigrationAttribute>()?.Id)
            .OfType<string>();
}
