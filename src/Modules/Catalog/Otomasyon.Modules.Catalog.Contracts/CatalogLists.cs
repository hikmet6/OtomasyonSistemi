namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>The most rows a list of the catalog returns; a screen whose list came full says that there may be more.</summary>
public static class CatalogLists
{
    public const int Products = 200;

    public const int BaseCodes = 500;

    /// <summary>Each list of the equivalence definitions: affixes, undefined affixes, relations, pairs, rules, exceptions, groups.</summary>
    public const int Equivalence = 500;

    /// <summary>Each list of one card's equivalents.</summary>
    public const int Equivalents = 200;
}
