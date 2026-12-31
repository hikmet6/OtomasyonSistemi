using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>Column lengths and limits of the equivalence tables.</summary>
internal static class EquivalenceRules
{
    public const int TokenLength = 20;
    public const int ClassLength = 40;
    public const int ClassCodesLength = 200;
    public const int MaxClasses = 5;
    public const int DescriptionLength = 200;
    public const int NoteLength = 500;
    public const int KeyLength = 160;
    public const int BaseLength = 80;
    public const int PatternLength = 20;
    public const int GroupNameLength = 100;

    /// <summary>The affix text a card row keeps: an unclassified run can be longer than any dictionary token.</summary>
    public const int ProductTokenLength = 60;
    public const int ListCount = CatalogLists.Equivalence;
}
