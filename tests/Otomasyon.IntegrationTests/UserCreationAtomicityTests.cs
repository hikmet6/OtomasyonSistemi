using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>A new user and its roles are saved together: when the roles fail, no user without roles stays behind to hold the name.</summary>
public sealed class UserCreationAtomicityTests(UserCreationAtomicityTests.Factory factory) : IClassFixture<UserCreationAtomicityTests.Factory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_whose_roles_cannot_be_saved_is_not_created_and_can_be_created_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var role = (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!.Single(r => r.Name == StartingRoles.Sales);
        var request = new CreateUserRequest("yarim.kalan", "Yarım Kalan", TestUsers.Password, RoleIds: [role.Id]);

        factory.Roles.Fail = true;
        using var failed = await admin.PostAsJsonAsync("/api/users", request, Ct);
        factory.Roles.Fail = false;
        var after = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!;
        using var again = await admin.PostAsJsonAsync("/api/users", request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.DoesNotContain(after, u => u.UserName == request.UserName);
        Assert.True(again.StatusCode == HttpStatusCode.Created, await again.Content.ReadAsStringAsync(Ct));
        Assert.Equal([role.Id], (await again.Content.ReadFromJsonAsync<UserSummary>(Ct))!.Roles.Select(r => r.Id));
    }

    public sealed class Factory : OtomasyonApiFactory
    {
        internal RoleFailure Roles { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<IUserValidator<AppUser>>(Roles));
        }
    }

    /// <summary>Refuses a user who is already stored: the creation passes, giving the roles does not.</summary>
    internal sealed class RoleFailure : IUserValidator<AppUser>
    {
        public bool Fail { get; set; }

        public async Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user) =>
            Fail && await manager.Users.AnyAsync(u => u.Id == user.Id, Ct)
                ? IdentityResult.Failed(new IdentityError { Code = "Test", Description = "Roller kaydedilemedi." })
                : IdentityResult.Success;
    }
}
