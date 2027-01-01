using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Sessions;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class ServerAddressTests
{
    [Theory]
    [InlineData("sunucu.ornek.com", "https://sunucu.ornek.com/")]
    [InlineData("  sunucu.ornek.com \t", "https://sunucu.ornek.com/")]
    [InlineData("SUNUCU.ornek.com/", "https://sunucu.ornek.com/")]
    [InlineData("sunucu:8443", "https://sunucu:8443/")]
    [InlineData("localhost:5094", "https://localhost:5094/")]
    [InlineData("https://sunucu.ornek.com", "https://sunucu.ornek.com/")]
    [InlineData("HTTPS://sunucu.ornek.com:443", "https://sunucu.ornek.com/")]
    [InlineData("https://10.0.0.5:8443", "https://10.0.0.5:8443/")]
    [InlineData("http://localhost:5094", "http://localhost:5094/")]
    [InlineData("http://127.0.0.1:5094", "http://127.0.0.1:5094/")]
    [InlineData("http://[::1]:5094", "http://[::1]:5094/")]
    public void Reads_what_people_type_as_the_address_of_a_server(string text, string expected)
    {
        Assert.True(ServerAddress.TryRead(text, out var address, out var problem));
        Assert.Equal(expected, address.AbsoluteUri);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData(null, DesktopTexts.AddressMissing)]
    [InlineData("", DesktopTexts.AddressMissing)]
    [InlineData("   ", DesktopTexts.AddressMissing)]
    [InlineData("http://sunucu.ornek.com", DesktopTexts.HttpElsewhere)]
    [InlineData("HTTP://10.0.0.5:5094", DesktopTexts.HttpElsewhere)]
    [InlineData("http://localhost.ornek.com", DesktopTexts.HttpElsewhere)]
    [InlineData("http://127.0.0.1.ornek.com", DesktopTexts.HttpElsewhere)]
    [InlineData("http://localhost@ornek.com", DesktopTexts.HttpElsewhere)]
    [InlineData("ftp://sunucu.ornek.com", DesktopTexts.OtherScheme)]
    [InlineData("file://sunucu/paylasim", DesktopTexts.OtherScheme)]
    [InlineData("https://ayse:sifre@sunucu.ornek.com", DesktopTexts.MoreThanAddress)]
    [InlineData("ayse@sunucu.ornek.com", DesktopTexts.MoreThanAddress)]
    [InlineData("sunucu.ornek.com/giris", DesktopTexts.MoreThanAddress)]
    [InlineData("https://sunucu.ornek.com/?kim=ayse", DesktopTexts.MoreThanAddress)]
    [InlineData("https://sunucu.ornek.com?kim=ayse", DesktopTexts.MoreThanAddress)]
    [InlineData("https://sunucu.ornek.com#giris", DesktopTexts.MoreThanAddress)]
    [InlineData("iki kelime", DesktopTexts.NoAddress)]
    [InlineData("https://", DesktopTexts.NoAddress)]
    [InlineData("sunucu:kapi", DesktopTexts.NoAddress)]
    [InlineData("javascript:alert(1)", DesktopTexts.NoAddress)]
    public void Refuses_everything_else_with_the_reason(string? text, string reason)
    {
        Assert.False(ServerAddress.TryRead(text, out var address, out var problem));
        Assert.Null(address);
        Assert.Equal(reason, problem);
    }
}
