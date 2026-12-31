using System.Net;
using Otomasyon.Modules.Organization;

namespace Otomasyon.Modules.Organization.Tests;

public sealed class IpRangeTests
{
    [Theory]
    [InlineData("192.168.1.0/24", "192.168.1.0", true)]
    [InlineData("192.168.1.0/24", "192.168.1.255", true)]
    [InlineData("192.168.1.0/24", "192.168.2.1", false)]
    [InlineData("10.0.0.0/8", "10.200.3.4", true)]
    [InlineData("10.0.0.0/8", "11.0.0.1", false)]
    [InlineData("192.168.1.128/25", "192.168.1.200", true)]
    [InlineData("192.168.1.128/25", "192.168.1.100", false)]
    [InlineData("0.0.0.0/0", "8.8.8.8", true)]
    [InlineData("203.0.113.7", "203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("2001:db8::/32", "2001:db8:abcd::1", true)]
    [InlineData("2001:db8::/32", "2001:db9::1", false)]
    [InlineData("::1", "::1", true)]
    public void A_range_contains_the_addresses_inside_it(string range, string address, bool expected)
    {
        Assert.True(IpRange.TryParse(range, out var parsed));

        Assert.Equal(expected, parsed.Contains(IPAddress.Parse(address)));
    }

    [Fact]
    public void An_ipv4_address_mapped_into_ipv6_counts_as_the_ipv4_address()
    {
        Assert.True(IpRange.TryParse("192.168.1.0/24", out var range));

        Assert.True(range.Contains(IPAddress.Parse("::ffff:192.168.1.20")));
        Assert.False(range.Contains(IPAddress.Parse("::ffff:192.168.2.20")));
    }

    [Fact]
    public void An_ipv4_range_never_contains_an_ipv6_address()
    {
        Assert.True(IpRange.TryParse("0.0.0.0/0", out var range));

        Assert.False(range.Contains(IPAddress.Parse("2001:db8::1")));
    }

    [Theory]
    [InlineData("192.168.1.0/33")]
    [InlineData("192.168.1.0/-1")]
    [InlineData("192.168.1.0/")]
    [InlineData("192.168.1.0/a")]
    [InlineData("192.168.1.5/24")] // host bits set
    [InlineData("2001:db8::/129")]
    [InlineData("300.1.1.1")]
    [InlineData("192.168.1")] // short forms are not read as 192.168.0.1
    [InlineData("3232235777")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("fe80::1%eth0")]
    public void Text_that_is_not_a_network_is_refused(string text) => Assert.False(IpRange.TryParse(text, out _));

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.0/8", true)]
    [InlineData("127.20.0.0/16", true)]
    [InlineData("0.0.0.0/0", true)]
    [InlineData("64.0.0.0/2", true)]
    [InlineData("::1", true)]
    [InlineData("::/0", true)]
    [InlineData("::/64", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("128.0.0.0/8", false)]
    [InlineData("192.168.1.0/24", false)]
    [InlineData("2001:db8::/32", false)]
    public void A_range_with_an_address_of_the_server_itself_is_recognised(string text, bool expected)
    {
        Assert.True(IpRange.TryParse(text, out var range));

        Assert.Equal(expected, range.IncludesThisComputer);
    }

    [Fact]
    public void Null_is_refused() => Assert.False(IpRange.TryParse(null, out _));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData(" 192.168.1.0/24 ", "192.168.1.0/24")]
    [InlineData("203.0.113.7/32", "203.0.113.7")]
    [InlineData("2001:DB8::/32", "2001:db8::/32")]
    public void A_range_is_written_in_its_canonical_form(string text, string expected)
    {
        Assert.True(IpRange.TryParse(text, out var range));

        Assert.Equal(expected, range.Format());
    }
}
