namespace Otomasyon.Web.Ui.Auth;

/// <summary>Claim types the UI reads from the signed-in user, beyond the standard ones.</summary>
public static class UserClaims
{
    public const string FullName = "full_name";

    /// <summary>
    /// One per effective permission on this device's channel; the UI uses them only to hide what the
    /// user cannot do. The API checks every request on its own.
    /// </summary>
    public const string Permission = "permission";
}
