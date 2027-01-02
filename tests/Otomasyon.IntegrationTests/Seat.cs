using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The web's door, where a cookie is the device's key, and the desktop app's, where a token is.</summary>
public enum Door
{
    Web = 1,
    App = 2,
}

/// <summary>A browser or an app somebody signs in on. Whoever has its key comes from the same device, wherever they are.</summary>
internal sealed class Seat : IDisposable
{
    public const string Wrong = "Yanlis-sifre-9";

    private readonly BrowserClient? browser;
    private readonly DesktopClient? app;

    public Seat(OtomasyonApiFactory factory, Door door, string? key = null, string? address = null)
    {
        if (door == Door.App)
        {
            app = new DesktopClient(factory) { DeviceToken = key, RemoteIp = address };
            return;
        }

        browser = new BrowserClient(factory) { RemoteIp = address };
        browser.SetCookie(BrowserClient.DeviceCookie, key);
    }

    /// <summary>Known once an administrator approved it.</summary>
    public Guid DeviceId { get; private set; }

    public string Key => (browser is null ? app!.DeviceToken : browser.Cookie(BrowserClient.DeviceCookie))!;

    /// <summary>A new device the user has signed in on, approved for everybody.</summary>
    public static async Task<Seat> SignedInAsync(OtomasyonApiFactory factory, BrowserClient admin, Door door, UserSummary user)
    {
        var seat = new Seat(factory, door);
        Assert.Equal(403, await seat.SignInAsync(user.UserName));
        seat.DeviceId = Assert.Single(
            await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Status == DeviceStatus.Pending && d.RequestedBy?.Id == user.Id).Id;
        await LiveDevices.ApproveAsync(admin, seat.DeviceId, door == Door.App ? Channels.DesktopApp : Channels.Computer);
        Assert.Equal(200, await seat.SignInAsync(user.UserName));
        return seat;
    }

    /// <summary>Several of them, browsers and apps by turns.</summary>
    public static async Task<List<Seat>> SignedInAsync(OtomasyonApiFactory factory, BrowserClient admin, UserSummary user, int devices)
    {
        List<Seat> seats = [];
        for (var i = 0; i < devices; i++)
        {
            seats.Add(await SignedInAsync(factory, admin, i % 2 == 0 ? Door.Web : Door.App, user));
        }

        return seats;
    }

    /// <summary>The status of the answer; 403 is the right password on a device nobody approved.</summary>
    public async Task<int> SignInAsync(string userName, string password = TestUsers.Password) => (await AnswerAsync(userName, password)).Status;

    /// <summary>The status with the words of a refusal.</summary>
    public async Task<(int Status, string? Title)> AnswerAsync(string userName, string password)
    {
        using var answer = browser is null ? await app!.LoginAsync(userName, password) : await browser.LoginAsync(userName, password);
        return ((int)answer.StatusCode, await DesktopClient.MemberAsync(answer, "title"));
    }

    public async Task<List<int>> GuessAsync(string userName, int times)
    {
        List<int> answers = [];
        for (var i = 0; i < times; i++)
        {
            answers.Add(await SignInAsync(userName, Wrong));
        }

        return answers;
    }

    public void Dispose()
    {
        browser?.Dispose();
        app?.Dispose();
    }
}
