using System.Net;
using System.Text.Json;
using Otomasyon.Desktop.Tests.Core;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>
/// The company's logo on its way into a page: the browser asks for its address and is answered by the program. "Yazdır" on a paper waits until the picture is
/// there or has failed, so each question needs its answer.
/// </summary>
[Collection(TabStage.Collection)]
public sealed class TabViewLogoTests
{
    [Fact(Explicit = true)]
    public Task A_page_gets_the_picture_or_hears_that_there_is_none() => TabStage.RunAsync(async stage =>
    {
        var view = await stage.OpenDrawnAsync(new StageFrame());

        stage.Server = () => Task.FromResult(CompanyLogoTests.Picture(CompanyLogoTests.Png(30, 10)));
        Assert.Equal("30 wide", await PictureAsync('a'));
        // Said as it is, and the browser is not to guess: what the server holds came from a file of somebody.
        Assert.Equal("200 image/png nosniff", await AskAsync('a', """
            await fetch(address).then(answer => [answer.status, answer.headers.get('content-type'), answer.headers.get('x-content-type-options')].join(' '))
            """));

        stage.Server = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.Equal("none", await PictureAsync('b'));
        stage.Server = () => throw new HttpRequestException();
        Assert.Equal("none", await PictureAsync('c'));

        Task<string> PictureAsync(char hash) => AskAsync(hash, """
            await new Promise(done => { const logo = new Image(); logo.onload = () => done(logo.naturalWidth + ' wide'); logo.onerror = () => done('none'); logo.src = address; })
            """);

        async Task<string> AskAsync(char hash, string question)
        {
            await TabStage.JsAsync(view, $$"""
                window.said = null;
                void (async address => { window.said = {{question}}; })('/api/company/logo/{{new string(hash, 64)}}');
                """);
            var said = "null";
            await TabStage.UntilAsync(async () => (said = await TabStage.JsAsync(view, "window.said")) != "null", "the answer about the logo");
            return JsonSerializer.Deserialize<string>(said)!;
        }
    });
}
