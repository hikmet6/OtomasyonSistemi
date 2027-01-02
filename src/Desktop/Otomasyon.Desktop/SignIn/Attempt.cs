namespace Otomasyon.Desktop.SignIn;

/// <summary>A name and a password the server is asked with. No record: that would show the password wherever it is written as text.</summary>
/// <param name="server">The one it was typed for. No other gets it.</param>
/// <param name="typed">When, as the clock of the program counts.</param>
internal sealed class Attempt(string userName, string password, Uri? server, long typed)
{
    public string UserName { get; } = userName;

    public string Password { get; } = password;

    public Uri? Server { get; } = server;

    public long Typed { get; } = typed;
}
