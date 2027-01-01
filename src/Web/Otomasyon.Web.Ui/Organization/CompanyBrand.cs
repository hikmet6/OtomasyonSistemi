using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Web.Ui.Organization;

/// <summary>
/// The company's logo where the program and its papers show it. Whoever shows it reads it anew as it opens, so a change needs no
/// restart; until it is read, or when it cannot be, the place looks as it does without a logo.
/// </summary>
public sealed class CompanyBrand(ICompanyClient client)
{
    /// <summary>Raised when the logo or the name is another one.</summary>
    public event Action? Changed;

    public string? Name { get; private set; }

    /// <summary>The address of the logo; null without one.</summary>
    public string? LogoAddress { get; private set; }

    /// <summary>False when it could not be read: what was known stays.</summary>
    public async Task<bool> RefreshAsync()
    {
        if ((await client.GetAsync()).Value is not { } company)
        {
            return false;
        }

        Show(company);
        return true;
    }

    /// <summary>What the settings page has just read or saved.</summary>
    public void Show(CompanyDetails company)
    {
        var address = company.Logo is { } logo ? client.LogoAddress(logo) : null;
        if ((company.Name, address) != (Name, LogoAddress))
        {
            (Name, LogoAddress) = (company.Name, address);
            Changed?.Invoke();
        }
    }
}
