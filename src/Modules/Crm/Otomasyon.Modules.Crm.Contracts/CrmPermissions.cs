namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>Permission keys owned by the Crm module.</summary>
public static class CrmPermissions
{
    /// <summary>The contact persons of a company: name and role.</summary>
    public const string ContactsView = "Crm.Contacts.View";

    /// <summary>Sees the phones, e-mail and note of a contact person (personal data under KVKK).</summary>
    public const string ContactsDetails = "Crm.Contacts.Details";
    public const string ContactsManage = "Crm.Contacts.Manage";

    public const string ActivitiesView = "Crm.Activities.View";
    public const string ActivitiesManage = "Crm.Activities.Manage";

    /// <summary>The quotes with their prices.</summary>
    public const string QuotesView = "Crm.Quotes.View";

    /// <summary>Writes quotes. It includes seeing them: the answer of a save is the whole quote.</summary>
    public const string QuotesManage = "Crm.Quotes.Manage";

    /// <summary>Sees and changes the discounts of a customer (Müşteri İskontosu).</summary>
    public const string DiscountsManage = "Crm.Discounts.Manage";

    /// <summary>Changes what new quotes start with and what every quote PDF ends with (Teklif Ayarları).</summary>
    public const string QuoteSettingsManage = "Crm.QuoteSettings.Manage";

    /// <summary>The quote list with its amounts as an Excel file.</summary>
    public const string QuotesExport = "Crm.Quotes.Export";
}
