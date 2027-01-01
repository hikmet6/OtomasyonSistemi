using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Web.Ui.Organization;

public static class CompanyTexts
{
    public const string Title = "Firma Bilgileri";
}

/// <summary>The boxes of Firma Bilgileri.</summary>
public sealed class CompanyForm
{
    public string? Name { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Website { get; set; }

    public string? TaxOffice { get; set; }

    public string? TaxNumber { get; set; }

    public static CompanyForm Of(CompanyDetails company) => new()
    {
        Name = company.Name, Address = company.Address, Phone = company.Phone, Email = company.Email,
        Website = company.Website, TaxOffice = company.TaxOffice, TaxNumber = company.TaxNumber,
    };

    /// <summary>What is typed, as the server keeps it: an emptied box and one that was always empty are the same.</summary>
    public SaveCompanyRequest Request(byte[]? version) => new(
        Clean(Name), Clean(Address), Clean(Phone), Clean(Email), Clean(Website), Clean(TaxOffice), Clean(TaxNumber), version);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
