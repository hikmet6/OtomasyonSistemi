using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Web.Ui.Catalog;

/// <summary>The note the product card shows under a full code that was read: what its base code means for the card.</summary>
public static class BaseCodeNotes
{
    /// <summary>
    /// What the derived base code means for the card: chosen differently (the save is refused), new (opened on save), or without
    /// dimensions; null when nothing needs saying. <paramref name="known"/> are the base codes of the category the card has at
    /// hand, the one chosen on it (<paramref name="chosenId"/>) among them when it could be read.
    /// </summary>
    public static (string Text, Color Color)? Of(DesignationPreview read, Guid? chosenId, IReadOnlyList<BaseCodeSummary> known)
    {
        var selected = known.FirstOrDefault(b => b.Id == chosenId);
        if (read is not { BaseCode: { } derived, DerivedCanonicalCode: { } canonical })
        {
            return chosenId is null && read.Status != ParseStatus.Manual
                ? (read.BaseCode is null
                    ? ("Tam koddan ana kod okunamadı; gerekiyorsa ana kodu elle seçin (kart Elle işaretlenir).", Color.Warning)
                    : ("Tam koddan ana kod kesin okunamadı; kart Belirsiz kalır ve kaydedince ana kod açılmaz.", Color.Warning))
                : WithoutSize(selected) is { } bare ? ($"{bare} ana kodunun ölçüsü girilmemiş; ölçü aramasında görünmez. Ana Kodlar ekranından girin.", Color.Warning) : null;
        }

        var existing = known.FirstOrDefault(b => b.CanonicalCode == canonical);
        if (chosenId is { } chosen && existing?.Id != chosen)
        {
            return ($"Tam kod {derived} ana kodunu gösteriyor; seçilen ana kod {selected?.Code ?? "?"}. Seçimi kaldırın ya da düzeltin.", Color.Error);
        }

        if (existing is null)
        {
            return ($"{derived} ana kodu yok; kaydedince açılır. Ölçülerini sonra Ana Kodlar ekranından girin.", Color.Info);
        }

        return WithoutSize(existing) is { } unsized
            ? ($"{unsized} ana kodunun ölçüsü girilmemiş; ölçü aramasında görünmez. Ana Kodlar ekranından girin.", Color.Warning)
            : null;
    }

    /// <summary>The code of a base code no dimension was entered for; null when it has some, or there is none.</summary>
    public static string? WithoutSize(BaseCodeSummary? baseCode) =>
        baseCode is { Values.Count: 0, Belt: null } bare ? bare.Code : null;
}
