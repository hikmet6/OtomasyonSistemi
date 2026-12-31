using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm;

/// <summary>A refused form: the request field and the Turkish reason.</summary>
internal sealed record CrmProblem(string Field, string Message);

/// <summary>What the forms of the module ask for, without the database.</summary>
internal static class CrmRules
{
    public const int KeyLength = 64;

    /// <summary>How far ahead of the server the clock of a device may be: "now" typed there is not the future.</summary>
    public static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(5);

    public static CrmProblem? CheckKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? new("idempotencyKey", "İşlem anahtarı gerekli.")
        : key.Length > KeyLength ? new("idempotencyKey", $"İşlem anahtarı en çok {KeyLength} karakter olabilir.")
        : null;

    /// <summary>
    /// The id of what a form creates, made from its key and whom the key belongs to (a party; for a quote the company), so the primary key refuses the same form a second time. These ids are
    /// stored: neither the format nor a prefix may ever change (ADR 0009).
    /// </summary>
    public static Guid IdOf(string prefix, Guid ownerId, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{prefix}:{ownerId:D}:{key}")).AsSpan(0, 16));

    /// <summary>The form with its texts trimmed and the empty ones null, or why it cannot be saved.</summary>
    public static (SaveContactRequest? Clean, CrmProblem? Problem) Check(SaveContactRequest request)
    {
        var clean = request with
        {
            FullName = Clean(request.FullName) ?? string.Empty,
            Role = Clean(request.Role),
            Mobile = Clean(request.Mobile),
            Phone = Clean(request.Phone),
            Email = Clean(request.Email),
            Note = Clean(request.Note),
        };

        CrmProblem? problem =
            clean.FullName.Length is 0 or > ContactLimits.FullName ? new("fullName", $"Ad soyad gerekli ve en fazla {ContactLimits.FullName} karakter olabilir.")
            : clean.Role?.Length > ContactLimits.Role ? new("role", $"Görevi en fazla {ContactLimits.Role} karakter olabilir.")
            : clean.Mobile?.Length > ContactLimits.Phone ? new("mobile", $"Cep telefonu en fazla {ContactLimits.Phone} karakter olabilir.")
            : clean.Phone?.Length > ContactLimits.Phone ? new("phone", $"Telefon en fazla {ContactLimits.Phone} karakter olabilir.")
            : clean.Email is { } email && (email.Length > ContactLimits.Email || !IsEmail(email)) ? new("email", "Geçerli bir e-posta adresi girin.")
            : clean.Note?.Length > ContactLimits.Note ? new("note", $"Not en fazla {ContactLimits.Note} karakter olabilir.")
            : null;
        return problem is null ? (clean, null) : (null, problem);
    }

    /// <summary>The form with its text trimmed, or why it cannot be saved. Whose person was chosen is the caller's to look up.</summary>
    public static (SaveActivityRequest? Clean, CrmProblem? Problem) Check(SaveActivityRequest request, DateTimeOffset now)
    {
        var text = Clean(request.Text) ?? string.Empty;
        CrmProblem? problem =
            !Enum.IsDefined(request.Kind) ? new("kind", "Tür Telefon, Ziyaret, E-posta ya da Not olmalı.")
            : request.OccurredAt < IstanbulTime.StartOf(ReportDays.First) ? new("occurredAt", "Tarih 01.01.2000 ya da sonrası olmalı.")
            : request.OccurredAt > now + ClockSlack ? new("occurredAt", "Tarih ve saat ileride olamaz.")
            : text.Length is 0 or > ActivityLimits.Text ? new("text", $"Açıklama gerekli ve en fazla {ActivityLimits.Text} karakter olabilir.")
            : null;
        return problem is null ? (request with { Text = text }, null) : (null, problem);
    }

    public static CrmProblem? CheckPage(int skip, int take) =>
        skip < 0 ? new("skip", "Atlanacak satır sayısı eksi olamaz.")
        : take is < 1 or > ActivityLimits.MaxPageSize ? new("take", $"Bir sayfada 1 ile {ActivityLimits.MaxPageSize} arası satır istenebilir.")
        : null;

    private static bool IsEmail(string text) => MailAddress.TryCreate(text, out var address) && address.Address == text;

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
