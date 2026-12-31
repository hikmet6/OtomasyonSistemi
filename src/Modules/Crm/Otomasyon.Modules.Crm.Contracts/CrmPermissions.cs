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
    public const string QuotesManage = "Crm.Quotes.Manage";
}
