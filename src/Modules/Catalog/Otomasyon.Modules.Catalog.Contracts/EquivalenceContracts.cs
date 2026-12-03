namespace Otomasyon.Modules.Catalog.Contracts;

/// <summary>Where an affix (Ek Kod) is written: after the base code, before it, or as the series letters that are part of the base code (NU, UC, LM).</summary>
public enum AffixPosition
{
    Suffix = 1,
    Prefix = 2,
    Series = 3,
}

/// <summary>Whether an affix changes the product (Belirleyici Ek, its classes go into the key) or not (Nötr Ek).</summary>
public enum AffixEffect
{
    Neutral = 1,
    Determining = 2,
}

/// <summary>
/// How a card's full code was read (Ayrıştırma Durumu): not yet (Bekliyor), into an equivalence key (Ayrıştı),
/// not cleanly (Belirsiz: an unclassified affix, an ambiguous split or no base code), or not at all because its
/// category lists equivalents by hand or its base code was chosen by hand (Elle).
/// </summary>
public enum ParseStatus
{
    Pending = 0,
    Parsed = 1,
    Ambiguous = 2,
    Manual = 3,
}

/// <summary>A base code alias (Ana Kod Eşi): the same product (Tam, the key uses the target code) or a conditional one (Koşullu, the key is kept).</summary>
public enum BaseCodeAliasKind
{
    Full = 1,
    Conditional = 2,
}

/// <summary>What a card exception (Kart İstisnası) says about two cards: equivalent, not equivalent, or conditionally equivalent.</summary>
public enum EquivalenceOverrideKind
{
    Equivalent = 1,
    NotEquivalent = 2,
    Conditional = 3,
}

/// <summary>Where a dictionary entry came from: the owner's Excel list (loaded with the defaults) or typed in by hand.</summary>
public enum AffixSource
{
    Excel = 1,
    Manual = 2,
}
