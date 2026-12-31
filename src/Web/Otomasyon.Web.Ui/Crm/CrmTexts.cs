using MudBlazor;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>Turkish texts of the company card's contact persons and activities.</summary>
public static class CrmTexts
{
    /// <summary>Under every free text about a person or a company (KVKK).</summary>
    public const string SensitiveHint = "Sağlık, din, siyasi görüş gibi hassas kişisel bilgileri yazmayın.";

    /// <summary>The one place that writes the address of a company card.</summary>
    public static string CardAddress(Guid partyId) => $"/cari-kartlar/{partyId}";

    public static string KindOf(ActivityKind kind) => kind switch
    {
        ActivityKind.Phone => "Telefon",
        ActivityKind.Visit => "Ziyaret",
        ActivityKind.Email => "E-posta",
        ActivityKind.Note => "Not",
        _ => string.Empty,
    };

    public static string IconOf(ActivityKind kind) => kind switch
    {
        ActivityKind.Phone => Icons.Material.Filled.Phone,
        ActivityKind.Visit => Icons.Material.Filled.DirectionsWalk,
        ActivityKind.Email => Icons.Material.Filled.Email,
        _ => Icons.Material.Filled.Notes,
    };

    /// <summary>Who wrote the record, and who changed it when: "Ayşe Kaya · düzenlendi: Ali Veli, 03.01.2027 10:15".</summary>
    public static string WrittenBy(ActivityInfo activity)
    {
        var written = activity.CreatedByName ?? "—";
        if (activity.UpdatedAt is not { } at)
        {
            return written;
        }

        return $"{written} · düzenlendi: {(activity.UpdatedByName is { } who ? who + ", " : string.Empty)}{OperationTexts.Time(at)}";
    }
}
