using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>One feature of a module with its actions: a branch of the Modül › Özellik › İşlem tree.</summary>
public sealed record PermissionFeature(string Name, IReadOnlyList<PermissionDefinition> Actions);

public sealed record PermissionModule(string Name, IReadOnlyList<PermissionFeature> Features);

/// <summary>Arranges the flat permission catalog into the tree the role and user screens show.</summary>
public static class PermissionTree
{
    public static IReadOnlyList<PermissionModule> Build(IEnumerable<PermissionDefinition> catalog) =>
    [
        .. catalog
            .GroupBy(p => p.Module, StringComparer.Ordinal)
            .OrderBy(module => module.Key, StringComparer.Ordinal)
            .Select(module => new PermissionModule(
                module.Key,
                [.. module
                    .GroupBy(p => p.Feature, StringComparer.Ordinal)
                    .OrderBy(feature => feature.Key, StringComparer.Ordinal)
                    .Select(feature => new PermissionFeature(feature.Key, [.. feature.OrderBy(p => p.Action, StringComparer.Ordinal)]))])),
    ];

    /// <summary>A catalog entry rebuilt from a three-part key, for screens that only know keys.</summary>
    public static PermissionDefinition FromKey(string key)
    {
        var parts = key.Split('.');
        return parts.Length == 3
            ? new PermissionDefinition(key, parts[0], parts[1], parts[2], string.Empty)
            : new PermissionDefinition(key, key, string.Empty, string.Empty, string.Empty);
    }
}
