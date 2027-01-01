using System.Text.RegularExpressions;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>The files a page can get: those of the program, and no others however it asks.</summary>
public sealed class PageFilesTests
{
    private static readonly PageFiles Files = new();

    [Fact]
    public void Everything_the_host_page_asks_for_is_there()
    {
        using var reader = new StreamReader(Files.GetFileInfo("index.html").CreateReadStream());
        var asked = Regex.Matches(reader.ReadToEnd(), """(?:src|href)="([^"]+\.(?:css|js))" """.Trim()).Select(match => match.Groups[1].Value).ToList();

        Assert.Equal(6, asked.Count);
        // Blazor's script asks for the list of the components' scripts by itself.
        Assert.All([.. asked, "_framework/blazor.modules.json"], address => Assert.NotEqual(0, Files.GetFileInfo(address).Length));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/index.html")]
    [InlineData("../index.html")]
    [InlineData("css/../index.html")]
    [InlineData("css/..%2findex.html")]
    [InlineData(@"css\app.css")]
    [InlineData("INDEX.HTML")]
    [InlineData("css")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("../../../../../../Windows/win.ini")]
    [InlineData(@"\\localhost\c$\Windows\win.ini")]
    [InlineData("Otomasyon.Desktop.dll")]
    public void Nothing_else_is(string address)
    {
        Assert.False(Files.GetFileInfo(address).Exists);
        Assert.False(Files.GetDirectoryContents(address).Exists);
    }
}
