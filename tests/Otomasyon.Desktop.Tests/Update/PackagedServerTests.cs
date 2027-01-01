using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

public sealed class PackagedServerTests
{
    /// <summary>Only deploy/masaustu-paket.sh writes one in; a program built here asks for its server.</summary>
    [Fact]
    public void A_program_that_was_not_packaged_knows_no_server() => Assert.Null(PackagedServer.Address);
}
