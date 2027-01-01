namespace Otomasyon.Desktop.SignIn;

/// <summary>A name and a password the server is asked with. No record: that would show the password wherever it is written as text.</summary>
internal sealed class Attempt(string userName, string password)
{
    public string UserName { get; } = userName;

    public string Password { get; } = password;
}
