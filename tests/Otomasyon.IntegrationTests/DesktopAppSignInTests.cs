using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Auth;

namespace Otomasyon.IntegrationTests;

/// <summary>The desktop app's own way in (ADR 0034) against the real server: a computer waits for its approval once and is known from then on.</summary>
public sealed class DesktopAppSignInTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    [Fact]
    public async Task A_new_computer_waits_for_its_approval_once_and_is_known_afterwards()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "masa.ayse", [IdentityPermissions.UsersView]);
        var computer = new FakeComputer();
        using (var app = new DesktopApp(factory, computer))
        {
            await app.RunAsync(async () =>
            {
                var waiting = await app.Workspaces.SignInAsync(user.UserName, TestUsers.Password);
                Assert.Equal((SignInStatus.Refused, LoginOutcome.DevicePending), (waiting.Status, waiting.Refusal));
                Assert.Equal((LoginTexts.ForOutcome(LoginOutcome.DevicePending), false), (waiting.Text, waiting.ComputerNotKept));
                Assert.Empty(app.Workspaces.All);
                // What makes the next one the same computer, though nobody was let in.
                Assert.NotNull(computer.Token);
                var device = await DesktopDevices.OfAsync(admin, user.UserName);
                Assert.Equal((DeviceStatus.Pending, DesktopClient.Agent), (device.Status, device.UserAgent));

                await LiveDevices.ApproveAsync(admin, device.Id, Channels.DesktopApp);
                var workspace = await app.SignInAsync(user.UserName);

                Assert.Equal((user.Id, user.UserName, user.FullName), (workspace.User.Id, workspace.User.UserName, workspace.User.FullName));
                Assert.Contains(IdentityPermissions.UsersView, workspace.User.Permissions);
                Assert.Equal(1, await DesktopDevices.SessionsOfAsync(factory, user.Id));
            });
        }

        // Started again, with nothing but the token on the disk.
        using var later = new DesktopApp(factory, computer);
        await later.RunAsync(() => later.SignInAsync(user.UserName));
        Assert.Equal(DeviceStatus.Approved, (await DesktopDevices.OfAsync(admin, user.UserName)).Status);
    }

    [Fact]
    public async Task A_computer_that_was_forgotten_comes_back_as_a_new_one()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "masa.ayrilan", []);
        using var app = new DesktopApp(factory);
        await app.RunAsync(async () =>
        {
            await app.SignInNewAsync(admin, user.UserName);
            var first = (await DesktopDevices.OfAsync(admin, user.UserName)).Id;
            await LiveDevices.RevokeAsync(admin, first);
            Assert.Equal(LoginOutcome.DeviceRevoked, (await app.Workspaces.SignInAsync(user.UserName, TestUsers.Password)).Refusal);

            Assert.True(app.SignIn.ForgetThisComputer());

            Assert.Equal(LoginOutcome.DevicePending, (await app.Workspaces.SignInAsync(user.UserName, TestUsers.Password)).Refusal);
            var devices = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Where(device => device.RequestedBy?.UserName == user.UserName);
            Assert.Equal(
                [(DeviceStatus.Pending, false), (DeviceStatus.Revoked, true)],
                devices.Select(device => (device.Status, device.Id == first)).OrderBy(device => device.Item2));
        });
    }
}
