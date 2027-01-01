namespace Otomasyon.Desktop.Tests.Update;

/// <summary>What Velopack does at the start of the program, before there is a window.</summary>
public sealed class VelopackStartTests : IDisposable
{
    private readonly UpdateTrial _trial = new();

    public void Dispose() => _trial.Dispose();

    /// <summary>Nobody has checked it, and the server may have gone back to an older version on purpose.</summary>
    [Fact]
    public void A_newer_package_that_lies_there_is_not_put_in_place()
    {
        _trial.Offer(UpdateTrial.Newer);
        File.WriteAllBytes(_trial.Stored(UpdateTrial.Newer), _trial.Server.Files[UpdateTrial.NameOf(UpdateTrial.Newer)]);

        Program.Velopack().SetLocator(_trial.LocatorFor(UpdateTrial.Installed)).SetArgs([]).Run();

        Assert.Empty(_trial.Started);
    }
}
