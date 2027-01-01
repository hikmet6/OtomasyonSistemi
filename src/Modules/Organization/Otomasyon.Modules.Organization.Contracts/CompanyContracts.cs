using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Organization.Contracts;

/// <summary>What Firma Bilgileri takes, the same for its boxes and the server.</summary>
public static class CompanyLimits
{
    public const int Name = 200;
    public const int Address = 500;
    public const int Phone = 50;
    public const int Email = 200;
    public const int Website = 200;
    public const int TaxOffice = 100;

    /// <summary>10 digits (VKN) or 11 (TCKN).</summary>
    public const int TaxNumber = 11;

    public const int LogoBytes = 1024 * 1024;

    /// <summary>The longest side of a logo in pixels.</summary>
    public const int LogoSide = 3000;
}

/// <summary>Which logo there is: its hash names it in its address, so a stored copy is never the one of before.</summary>
public sealed record CompanyLogoInfo(string Hash, string ContentType);

/// <summary>
/// The company's own data (Firma Bilgileri, ADR 0033) for whoever is signed in. <see cref="RowVersion"/> covers the name too and is what
/// an edit window sends back; the logo is changed by itself.
/// </summary>
public sealed record CompanyDetails(
    string Name,
    string? Address = null,
    string? Phone = null,
    string? Email = null,
    string? Website = null,
    string? TaxOffice = null,
    string? TaxNumber = null,
    CompanyLogoInfo? Logo = null,
    byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>Replaces the company's data as a whole; refused with 409 when it changed since <see cref="RowVersion"/> was read.</summary>
public sealed record SaveCompanyRequest(
    string? Name,
    string? Address = null,
    string? Phone = null,
    string? Email = null,
    string? Website = null,
    string? TaxOffice = null,
    string? TaxNumber = null,
    byte[]? RowVersion = null);

/// <summary>
/// A picture for the logo; what it is, its bytes say: no name and no type is taken from the sender. It replaces the logo of
/// <see cref="SeenHash"/> (null: there was none) and is refused with 409 when another one stands.
/// </summary>
public sealed record SaveCompanyLogoRequest(byte[]? Content, string? SeenHash = null);

/// <summary>The logo for a document made on the server: PNG or JPEG, proven when it was saved.</summary>
public sealed record CompanyLogo(byte[] Content, string ContentType, string Hash);

/// <summary>The company as its papers say it; every field but the name may be empty.</summary>
public sealed record CompanyProfile(
    string Name, string? Address, string? Phone, string? Email, string? Website, string? TaxOffice, string? TaxNumber, CompanyLogo? Logo);

/// <summary>The company's data for documents other modules make on the server. Read anew at each call, so a change needs no restart.</summary>
public interface ICompanyProfile
{
    Task<CompanyProfile> GetAsync(CancellationToken cancellationToken = default);
}
