using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>The one picture of the server a page may have: which address it is, in whose name it is read, and how often.</summary>
public sealed class CompanyLogoTests : IDisposable
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Address = "api/company/logo/" + Hash;
    private const string Path = "/" + Address;

    private readonly Desk desk = new();

    public void Dispose() => desk.Dispose();

    public static byte[] Png(int width, int height)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width)) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static HttpResponseMessage Picture(byte[] content) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } };

    [Theory]
    [InlineData("GET", "https://0.0.0.1/" + Address, Address)]
    [InlineData("HEAD", "https://0.0.0.1/" + Address, null)]
    [InlineData("PUT", "https://0.0.0.1/" + Address, null)]
    [InlineData("DELETE", "https://0.0.0.1/" + Address, null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/" + Hash + "?a=1", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/" + Hash + "/", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/" + Hash + "\n", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/" + Hash + "0", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/" + Hash + "/../../../users", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/../../users", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/..%2F..%2Fusers", null)]
    [InlineData("GET", "https://0.0.0.1/api/company/logo/", null)]
    [InlineData("GET", "https://0.0.0.1/api/company", null)]
    [InlineData("GET", "https://0.0.0.1/api/users", null)]
    [InlineData("GET", "https://0.0.0.1/teklifler/" + Address, null)]
    [InlineData("GET", "https://sunucu.ornek/" + Address, null)]
    [InlineData("GET", "http://0.0.0.1/" + Address, null)]
    public void A_page_gets_the_picture_at_this_address_and_nothing_else_under_the_api(string method, string uri, string? address) =>
        Assert.Equal(address, PageLogo.AddressIn(method, uri));

    [Fact]
    public Task It_is_read_once_in_the_persons_own_session_and_never_from_another_workspace() => desk.RunAsync(async () =>
    {
        byte[] content = [1, 2, 3];
        desk.Server.Answer = async (asked, _) =>
        {
            await Task.Yield();
            return asked.Path == Path ? Picture(content) : null;
        };
        var ayse = await desk.SignInAsync("ayse");
        var mehmet = await desk.SignInAsync("mehmet");

        var (first, second) = (ayse.Logo.ReadAsync(Address), ayse.Logo.ReadAsync(Address));
        Assert.Equal("image/png", (await first)!.ContentType);
        Assert.Equal(content, (await first)!.Content);
        Assert.Same(await first, await second);
        Assert.Same(await first, await ayse.Logo.ReadAsync(Address));
        Assert.Equal("Bearer " + FakeServer.TokenOf(1), Assert.Single(desk.Server.To(Path)).Authorization);

        Assert.NotSame(await first, await mehmet.Logo.ReadAsync(Address));
        Assert.Equal("Bearer " + FakeServer.TokenOf(2), desk.Server.To(Path)[1].Authorization);
        Assert.Equal(2, desk.Server.To(Path).Count);
    });

    [Fact]
    public Task Without_a_picture_there_is_none_and_the_next_who_asks_tries_again() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        desk.Server.Answer = (asked, _) => asked.Path == Path ? FakeServer.Status(HttpStatusCode.NotFound) : Task.FromResult<HttpResponseMessage?>(null);
        Assert.Null(await workspace.Logo.ReadAsync(Address));
        // An answer with something in it, as the server says what went wrong, is no picture either.
        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.InternalServerError })
        {
            desk.Server.Answer = (asked, _) => Task.FromResult<HttpResponseMessage?>(asked.Path == Path ? new(status) { Content = new StringContent("{}", null, "application/problem+json") } : null);
            Assert.Null(await workspace.Logo.ReadAsync(Address));
        }

        desk.Server.Answer = (_, _) => throw new HttpRequestException();
        Assert.Null(await workspace.Logo.ReadAsync(Address));
        desk.Server.Answer = (_, _) => throw new TaskCanceledException();
        Assert.Null(await workspace.Logo.ReadAsync(Address));

        desk.Server.Answer = (asked, _) => Task.FromResult<HttpResponseMessage?>(asked.Path == Path ? Picture([1]) : null);
        Assert.NotNull(await workspace.Logo.ReadAsync(Address));
        Assert.Equal(6, desk.Server.To(Path).Count);
    });

    [Fact]
    public Task Another_address_is_never_asked_for() => desk.RunAsync(async () =>
    {
        var workspace = await desk.SignInAsync("ayse");
        desk.Server.Forget();

        Assert.Null(await workspace.Logo.ReadAsync("api/users"));
        Assert.Null(await workspace.Logo.ReadAsync("api/company/logo/../../users"));

        Assert.DoesNotContain(desk.Server.Requests, asked => asked.Path.Contains("users", StringComparison.Ordinal));
    });
}
