using System.Net;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The sessions of the desktop app that ran out (ADR 0034): a sign-in clears away those of its own computer, in one step with opening the
/// new one, and neither stops nor is stopped by an administrator who takes a computer out of use at that moment.
/// </summary>
public sealed class DesktopSessionClearingTests(DesktopApiFactory factory) : IClassFixture<DesktopApiFactory>
{
    /// <summary>Whoever had them. Another computer's are refused as they are, and go with the next sign-in there.</summary>
    [Fact]
    public async Task A_sign_in_clears_away_what_ran_out_on_its_own_computer_and_on_no_other()
    {
        var (here, _, before) = await SignedInAsync("burada.onceki");
        var (there, _, other) = await SignedInAsync("orada.oturan");
        var next = await TestUsers.CreateAsync((await factory.AdministratorAsync()).Http, "burada.sonraki", []);
        async Task<(int Before, int Next, int Other)> SessionsAsync() =>
            (await DesktopDevices.SessionsOfAsync(factory, before.Id),
                await DesktopDevices.SessionsOfAsync(factory, next.Id),
                await DesktopDevices.SessionsOfAsync(factory, other.Id));
        try
        {
            factory.Clock.Offset = TimeSpan.FromHours(11);

            using var login = await here.LoginAsync(next.UserName, TestUsers.Password);
            using var again = await here.LoginAsync(next.UserName, TestUsers.Password);
            var (after, refused) = (await SessionsAsync(), await there.MeAsync());
            using var back = await there.LoginAsync(other.UserName, TestUsers.Password);

            Assert.Equal([200, 200, 200], new[] { login, again, back }.Select(r => (int)r.StatusCode));
            Assert.Equal(((0, 2, 1), HttpStatusCode.Unauthorized), (after, refused)); // the one from the first sign-in lasts and stays
            Assert.Equal(((0, 2, 1), HttpStatusCode.OK), (await SessionsAsync(), await there.MeAsync())); // the new one in place of the old
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
            here.Dispose();
            there.Dispose();
        }
    }

    /// <summary>
    /// A computer whose session ran out is taken out of use while somebody signs in at another one. A sign-in that cleared that session away
    /// too would come to it by its row, as the revocation does by its device. It is held where the first of the two comes in: each would
    /// then have what the other wants next, and SQL Server would end one of them (deadlock 1205).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_sign_in_beside_the_revocation_of_another_computer_is_carried_out_and_so_is_the_revocation(bool revokedFirst)
    {
        var admin = await factory.AdministratorAsync();
        var (revoked, deviceId, user) = await SignedInAsync(revokedFirst ? "once.iptal.edilen" : "sonra.iptal.edilen");
        var (app, _, colleague) = await SignedInAsync(revokedFirst ? "iptalden.sonra.giren" : "iptalden.once.giren");
        await DesktopDevices.RunOutAsync(factory, user.Id);
        Task<HttpResponseMessage> RevokeAsync() => admin.PostAsJsonAsync($"/api/devices/{deviceId}/revoke", new { });
        Task<HttpResponseMessage> SignInAsync() => app.LoginAsync(colleague.UserName, TestUsers.Password);

        var statuses = revokedFirst
            ? await HeldDesktopSession.MeetAsync(factory, user.Id, HeldDesktopSession.EntryOfDevice, RevokeAsync, SignInAsync)
            : await HeldDesktopSession.MeetAsync(factory, user.Id, HeldDesktopSession.Row, SignInAsync, RevokeAsync);

        Assert.Equal(revokedFirst ? [204, 200] : [200, 204], statuses);
        Assert.Equal((HttpStatusCode.OK, 0), (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        revoked.Dispose();
        app.Dispose();
    }

    /// <summary>The same at the one computer: the sign-in comes first, and the revocation that waited for it ends the new session as well.</summary>
    [Fact]
    public async Task A_sign_in_beside_the_revocation_of_its_own_computer_is_carried_out_and_so_is_the_revocation()
    {
        var admin = await factory.AdministratorAsync();
        var (app, deviceId, user) = await SignedInAsync("iptal.edilirken.giren");
        await DesktopDevices.RunOutAsync(factory, user.Id);

        var statuses = await HeldDesktopSession.MeetAsync(
            factory,
            user.Id,
            HeldDesktopSession.Row,
            () => app.LoginAsync(user.UserName, TestUsers.Password),
            () => admin.PostAsJsonAsync($"/api/devices/{deviceId}/revoke", new { }));

        Assert.Equal([200, 204], statuses);
        Assert.Equal((HttpStatusCode.Unauthorized, 0), (await app.MeAsync(), await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        app.Dispose();
    }

    /// <summary>One step: when it breaks off at its end nothing is gone and nothing is left behind, and the next sign-in opens one session.</summary>
    [Fact]
    public async Task A_sign_in_that_fails_changes_no_session()
    {
        var (app, _, user) = await SignedInAsync("yarida.kalan");
        await DesktopDevices.RunOutAsync(factory, user.Id);
        await DesktopDevices.SqlAsync(factory, "CREATE TRIGGER [identity].[TR_Test] ON [identity].[DesktopSessions] AFTER INSERT AS THROW 50001, 'Test.', 1;");
        try
        {
            using var failed = await app.LoginAsync(user.UserName, TestUsers.Password);

            Assert.Equal((HttpStatusCode.InternalServerError, 1), (failed.StatusCode, await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        }
        finally
        {
            await DesktopDevices.SqlAsync(factory, "DROP TRIGGER [identity].[TR_Test];");
        }

        using var login = await app.LoginAsync(user.UserName, TestUsers.Password);

        Assert.Equal((HttpStatusCode.OK, 1), (login.StatusCode, await DesktopDevices.SessionsOfAsync(factory, user.Id)));
        Assert.Equal(HttpStatusCode.OK, await app.MeAsync());
        app.Dispose();
    }

    private async Task<(DesktopClient App, Guid DeviceId, UserSummary User)> SignedInAsync(string userName)
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, userName, []);
        var (app, deviceId) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        return (app, deviceId, user);
    }
}
