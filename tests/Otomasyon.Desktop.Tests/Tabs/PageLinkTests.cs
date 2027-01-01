using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Tests.Tabs;

/// <summary>What an address a page wants to go to is: ours, another program's, or nobody's.</summary>
public sealed class PageLinkTests
{
    [Theory]
    [InlineData("https://0.0.0.1/", "/")]
    [InlineData("https://0.0.0.1/stok-durumu?marka=SKF%202RS&a=1#alt", "/stok-durumu?marka=SKF%202RS&a=1")]
    [InlineData("HTTPS://0.0.0.1/Raf", "/Raf")]
    public void Ours_is_a_path_with_its_query(string address, string path) => Assert.Equal(new PageLink(LinkTarget.App, path), PageLink.Of(address));

    [Theory]
    [InlineData("https://example.com/a?b=c%20d")]
    [InlineData("http://0.0.0.1/")]
    [InlineData("https://0.0.0.1:444/")]
    [InlineData("https://0.0.0.1.example.com/")]
    [InlineData("mailto:deneme@example.com?subject=a%20b")]
    [InlineData("tel:+902120000000")]
    public void Foreign_ones_go_outside_as_they_are(string address) => Assert.Equal(new PageLink(LinkTarget.Outside, address), PageLink.Of(address));

    [Theory]
    [InlineData("")]
    [InlineData("about:blank")]
    [InlineData("blob:https://0.0.0.1/0e8a")]
    [InlineData("data:text/html,a")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData(@"\\sunucu\pay\dosya.exe")]
    [InlineData("ms-settings:about")]
    [InlineData("ftp://example.com/")]
    [InlineData("/stok-durumu")]
    public void Everything_else_goes_nowhere(string address) => Assert.Equal(LinkTarget.Nowhere, PageLink.Of(address).Target);

    /// <summary>A name and a password before the host can make a foreign address look like ours.</summary>
    [Fact]
    public void An_address_that_only_looks_like_ours_is_not() => Assert.Equal(LinkTarget.Outside, PageLink.Of("https://0.0.0.1@example.com/").Target);
}
