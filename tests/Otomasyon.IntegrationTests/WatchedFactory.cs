using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The real devices on a clock a test can move, and every look at a password seen.</summary>
public class WatchedFactory : DesktopApiFactory
{
    internal WatchedHasher Hasher { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IPasswordHasher<AppUser>>(Hasher)));
    }
}

/// <summary>Looks at passwords as the application does. A test can count the looks and do something while one is taken.</summary>
internal sealed class WatchedHasher : PasswordHasher<AppUser>
{
    private int looks;
    private int looksAtUsers;

    /// <summary>The passwords that were compared with one of a user, or with nobody's when there is no such user.</summary>
    public int Looks => Volatile.Read(ref looks);

    /// <summary>Only those that were compared with one of a user.</summary>
    public int LooksAtUsers => Volatile.Read(ref looksAtUsers);

    /// <summary>Runs before each look, on the thread of its request.</summary>
    public Action? Before { get; set; }

    public override PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        Interlocked.Increment(ref looks);
        if (user.UserName is not null)
        {
            Interlocked.Increment(ref looksAtUsers);
        }

        Before?.Invoke();
        return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }
}
