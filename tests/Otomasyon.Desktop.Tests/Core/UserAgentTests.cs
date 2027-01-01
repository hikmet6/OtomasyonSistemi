using System.Net.Http.Headers;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class UserAgentTests
{
    [Fact]
    public void It_names_the_program_its_version_windows_and_the_computer() =>
        Assert.Equal("Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; MAGAZA-PC)", UserAgent.Of("2027.101.903", "10.0.19045", "MAGAZA-PC"));

    [Theory]
    [InlineData("MAĞAZA-ŞEF-ÜÇ", "MAGAZA-SEF-UC")]
    [InlineData("İŞ-ÖNÜ", "IS-ONU")]
    [InlineData("ığdır-çay", "igdir-cay")]
    [InlineData("DEPO(2);\\x", "DEPO_2___x")]
    [InlineData("仓库 1", "___1")]
    [InlineData("A\r\nX-Header: 1", "A__X-Header:_1")]
    public void A_name_a_header_cannot_hold_stays_readable_and_leaves_its_place_to_nothing_else(string computer, string named)
    {
        var agent = UserAgent.Of("2027.101.903", "10.0.19045", computer);

        Assert.Equal($"Otomasyon-Masaustu/2027.101.903 (Windows 10.0.19045; {named})", agent);
        // Checked as the client of the live connection does, which refuses what is no user agent.
        using var request = new HttpRequestMessage();
        request.Headers.Add("User-Agent", agent);
        Assert.Equal(2, request.Headers.UserAgent.Count);
        Assert.Equal($"Masaüstü uygulaması · {named}", DeviceNames.HintFrom(Channels.DesktopApp, agent));
    }

    [Fact]
    public void This_computer_has_one()
    {
        using var request = new HttpRequestMessage();
        request.Headers.Add("User-Agent", UserAgent.OfThisComputer("0.0.0"));

        Assert.Equal(new ProductInfoHeaderValue("Otomasyon-Masaustu", "0.0.0"), request.Headers.UserAgent.First());
    }
}
