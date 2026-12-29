using System.Net.Mail;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Parties;

/// <summary>A refused party card: the request field and the Turkish reason.</summary>
internal sealed record PartyProblem(string Field, string Message);

/// <summary>
/// The one place a party card is checked and written (issue 13 took it out of the endpoints so the Excel template and the
/// screen share it): title, kind, tax number by its check digits, e-mail, field lengths; a new card takes the next code.
/// </summary>
internal sealed class PartyWriter(PartiesDbContext db, ICompanyDirectory company)
{
    /// <summary>Opens a card; the code comes from the sequence. Saves at once unless <paramref name="save"/> is false. Only "Perakende" brings its own <paramref name="id"/>.</summary>
    public async Task<(Party? Party, PartyProblem? Problem)> CreateAsync(SavePartyRequest request, bool save, CancellationToken cancellationToken, Guid? id = null)
    {
        var party = new Party { Id = id ?? Guid.CreateVersion7() };
        if (Apply(request, party) is { } problem)
        {
            return (null, problem);
        }

        party.CompanyId = await company.GetCompanyIdAsync(cancellationToken);
        party.Code = await db.NextCodeAsync(cancellationToken);
        db.Parties.Add(party);
        if (save)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return (party, null);
    }

    /// <summary>Copies a checked request onto a tracked card; saving is the caller's.</summary>
    public static PartyProblem? Update(SavePartyRequest request, Party party) => Apply(request, party);

    /// <summary>Why the request cannot be a card, or null when it can.</summary>
    public static PartyProblem? Check(SavePartyRequest request) => Apply(request, null);

    /// <summary>The request as the card holds it now, to merge an import row's filled cells into.</summary>
    public static SavePartyRequest RequestOf(Party p) =>
        new(p.Title, p.Kind, p.TaxNumber, p.TaxOffice, p.Phone, p.Email, p.Address, p.IsCustomer, p.IsSupplier, p.IsActive);

    /// <summary>Checks the request and, when it is fine and a card is given, copies it onto the card.</summary>
    private static PartyProblem? Apply(SavePartyRequest request, Party? party)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        if (title.Length == 0 || title.Length > PartyRules.TitleLength)
        {
            return new("title", $"Unvan gerekli ve en fazla {PartyRules.TitleLength} karakter olabilir.");
        }

        if (SearchText.Fold(title).Length == 0)
        {
            return new("title", "Unvan yalnızca işaretlerden oluşamaz.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return new("kind", "Tür Firma ya da Şahıs olmalı.");
        }

        var taxNumber = Clean(request.TaxNumber);
        if (TaxNumberProblem(request.Kind, taxNumber) is { } taxProblem)
        {
            return new("taxNumber", taxProblem);
        }

        var email = Clean(request.Email);
        if (email is not null && (email.Length > PartyRules.EmailLength || !IsEmail(email)))
        {
            return new("email", "Geçerli bir e-posta adresi girin.");
        }

        var taxOffice = Clean(request.TaxOffice);
        if (taxOffice?.Length > PartyRules.TaxOfficeLength)
        {
            return new("taxOffice", $"Vergi dairesi en fazla {PartyRules.TaxOfficeLength} karakter olabilir.");
        }

        var phone = Clean(request.Phone);
        if (phone?.Length > PartyRules.PhoneLength)
        {
            return new("phone", $"Telefon en fazla {PartyRules.PhoneLength} karakter olabilir.");
        }

        var address = Clean(request.Address);
        if (address?.Length > PartyRules.AddressLength)
        {
            return new("address", $"Adres en fazla {PartyRules.AddressLength} karakter olabilir.");
        }

        if (party is null)
        {
            return null;
        }

        party.Title = title;
        party.Kind = request.Kind;
        party.TaxNumber = taxNumber;
        party.TaxOffice = taxOffice;
        party.Phone = phone;
        party.Email = email;
        party.Address = address;
        party.IsCustomer = request.IsCustomer;
        party.IsSupplier = request.IsSupplier;
        party.IsActive = request.IsActive;
        return null;
    }

    /// <summary>
    /// A company (Firma) has a 10-digit VKN. An individual (Şahıs) has an 11-digit TCKN, or a 10-digit VKN
    /// when working as a sole proprietor. Both are checked by their official check digits.
    /// </summary>
    private static string? TaxNumberProblem(PartyKind kind, string? number)
    {
        if (number is null)
        {
            return null;
        }

        var wellShaped = number.All(c => c is >= '0' and <= '9')
            && (number.Length == TaxNumber.VknLength || (kind == PartyKind.Individual && number.Length == TaxNumber.TcknLength));
        if (!wellShaped)
        {
            return "Vergi numarası yalnızca rakamlardan oluşmalı (VKN 10, TCKN 11 hane)"
                + (kind == PartyKind.Company ? "; firma için VKN girin." : ".");
        }

        if (number.Length == TaxNumber.VknLength)
        {
            return TaxNumber.IsValidVkn(number) ? null : "VKN geçerli değil: kontrol hanesi tutmuyor.";
        }

        return TaxNumber.IsValidTckn(number) ? null : "TCKN geçerli değil: kontrol haneleri tutmuyor.";
    }

    private static bool IsEmail(string text) => MailAddress.TryCreate(text, out var address) && address.Address == text;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
