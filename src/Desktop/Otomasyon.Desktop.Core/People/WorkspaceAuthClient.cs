using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.Desktop.Core.People;

/// <summary>Signing out on a screen means the whole workspace. Signing in is the window's, so no screen can do it.</summary>
internal sealed class WorkspaceAuthClient(Func<Task> signOut) : IAuthClient
{
    public Task<LoginOutcome> LoginAsync(string userName, string password) => Task.FromResult(LoginOutcome.Failed);

    public Task LogoutAsync() => signOut();
}
