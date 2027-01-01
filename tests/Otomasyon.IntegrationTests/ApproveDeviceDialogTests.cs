using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Devices;

namespace Otomasyon.IntegrationTests;

/// <summary>The window that approves a device: nobody is let on it whom the window does not show.</summary>
public sealed class ApproveDeviceDialogTests
{
    private static readonly UserReference Ayse = new(Guid.NewGuid(), "ayse", "Ayşe Yılmaz");
    private static readonly UserReference Mehmet = new(Guid.NewGuid(), "mehmet", "Mehmet Demir");

    /// <summary>The list of users cannot be read: the person who asked for the device is ticked, so the window names them and lets the tick be taken off.</summary>
    [Fact]
    public async Task The_people_a_device_is_limited_to_are_shown_also_when_the_users_cannot_be_read()
    {
        List<ApproveDeviceRequest> sent = [];
        await using var screen = await OpenAsync(Device(DeviceStatus.Pending, [], Ayse), users: null, sent);
        await screen.RunAsync(() => screen.Parts<MudSwitch<bool>>().Single().ValueChanged.InvokeAsync(false));

        Assert.Equal([("Ayşe Yılmaz (ayse)", true)], People(screen));

        await screen.ClickAsync("Onayla");
        Assert.Equal([Ayse.Id], Assert.Single(sent).AllowedUserIds);

        await screen.RunAsync(() => screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(false));
        await screen.ClickAsync("Onayla");
        Assert.Empty(sent[^1].AllowedUserIds!);
    }

    /// <summary>Somebody made passive since is not in the list of active users, but stays allowed on the device: the window shows them.</summary>
    [Fact]
    public async Task An_allowed_person_who_is_no_longer_active_is_shown_too()
    {
        List<ApproveDeviceRequest> sent = [];
        await using var screen = await OpenAsync(Device(DeviceStatus.Approved, [Ayse, Mehmet], Ayse), [Mehmet], sent);

        Assert.Equal([("Mehmet Demir (mehmet)", true), ("Ayşe Yılmaz (ayse) · pasif", true)], People(screen));

        await screen.ClickAsync("Kaydet");
        Assert.Equal(new[] { Ayse.Id, Mehmet.Id }.Order(), Assert.Single(sent).AllowedUserIds!.Order());
    }

    /// <summary>What the desktop app's device is, is settled: the window names it, offers no other and sends it along as it is.</summary>
    [Fact]
    public async Task The_desktop_app_is_shown_as_what_it_is_and_approved_without_a_choice()
    {
        List<ApproveDeviceRequest> sent = [];
        var (screen, window) = await OpenWindowAsync(Device(DeviceStatus.Pending, [], Ayse) with { Kind = Channels.DesktopApp }, [Ayse], sent);
        await using var _ = screen;

        Assert.Contains("Masaüstü uygulaması", await screen.HtmlAsync(window), StringComparison.Ordinal);
        Assert.Empty(screen.Parts<MudRadio<Channels>>());

        await screen.ClickAsync("Onayla");
        Assert.Equal(Channels.DesktopApp, Assert.Single(sent).Kind);
    }

    [Fact]
    public async Task A_browser_is_offered_a_phone_and_a_computer_and_not_the_app()
    {
        var (screen, window) = await OpenWindowAsync(Device(DeviceStatus.Pending, [], Ayse) with { Kind = Channels.None }, [Ayse], []);
        await using var _ = screen;

        Assert.Equal([Channels.Phone, Channels.Computer], screen.Parts<MudRadio<Channels>>().Select(r => r.GetState(x => x.Value)));
        Assert.DoesNotContain("Masaüstü", await screen.HtmlAsync(window), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_names_the_app_in_full_and_its_computer()
    {
        var device = Device(DeviceStatus.Approved, [], Ayse) with { Kind = Channels.DesktopApp, UserAgent = DesktopClient.Agent };
        await using var screen = ComponentRenderer.CreateFor([IdentityPermissions.DevicesView], services =>
        {
            services.AddSingleton(Fake.Of<IIdentityAdminClient>(
                (_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<RegisteredDeviceSummary>>.Success([device]))));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success([]))));
        });

        var page = await screen.HtmlAsync(await screen.ShowAsync<DevicesPage>([]));

        Assert.Contains(">Masaüstü uygulaması<", page, StringComparison.Ordinal);
        Assert.Contains("Masaüstü uygulaması · MAGAZA-PC", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; MAGAZA-PC)", "Masaüstü uygulaması · MAGAZA-PC")]
    [InlineData("Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045)", "Masaüstü uygulaması")]
    [InlineData("Otomasyon-Masaustu/2027.101.903", "Masaüstü uygulaması")]
    [InlineData("Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; )", "Masaüstü uygulaması")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36", "Windows · Chrome")]
    [InlineData(null, "Bilinmeyen tarayıcı")]
    public void A_device_is_described_by_what_it_calls_itself(string? userAgent, string hint) => Assert.Equal(hint, DeviceNames.HintFrom(userAgent));

    private static List<(string? Label, bool Ticked)> People(ComponentRenderer screen) =>
        [.. screen.Parts<MudCheckBox<bool>>().Select(b => (b.Label, b.GetState(x => x.Value)))];

    private static RegisteredDeviceSummary Device(DeviceStatus status, IReadOnlyList<UserReference> allowed, UserReference requester) => new(
        Guid.NewGuid(), "Depo telefonu", Channels.Phone, null, status, AllowAllUsers: false, allowed, requester, null, DateTimeOffset.UnixEpoch, null, null);

    private static async Task<ComponentRenderer> OpenAsync(RegisteredDeviceSummary device, IReadOnlyList<UserReference>? users, List<ApproveDeviceRequest> sent) =>
        (await OpenWindowAsync(device, users, sent)).Screen;

    private static async Task<(ComponentRenderer Screen, HtmlRootComponent Window)> OpenWindowAsync(
        RegisteredDeviceSummary device, IReadOnlyList<UserReference>? users, List<ApproveDeviceRequest> sent)
    {
        var screen = ComponentRenderer.CreateFor([IdentityPermissions.DevicesManage], services =>
        {
            services.AddSingleton(Fake.Of<IIdentityAdminClient>((name, args) =>
            {
                switch (name)
                {
                    case nameof(IIdentityAdminClient.GetDeviceAssignableUsersAsync):
                        return Task.FromResult<object>(users is null
                            ? ApiResult<IReadOnlyList<UserReference>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<UserReference>>.Success(users));
                    case nameof(IIdentityAdminClient.ApproveDeviceAsync):
                        sent.Add((ApproveDeviceRequest)args[1]!);
                        return Task.FromResult<object>(ApiResult.Failed(["Kaydedilemedi."]));
                    default:
                        throw new NotSupportedException(name);
                }
            }));
            services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success([]))));
        });
        var window = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ApproveDeviceDialog>("Cihaz", new DialogParameters { ["Device"] = device }));
        return (screen, window);
    }
}
