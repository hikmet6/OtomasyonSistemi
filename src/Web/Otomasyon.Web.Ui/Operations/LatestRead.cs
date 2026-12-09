namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// Numbers the reads a screen starts for one thing (a tapped row's card, a line's last price, a chosen product's stock),
/// so only the answer to the latest is used: a later tap, a changed customer or a cleared field overtakes a read still on
/// its way, and its answer is dropped (review 11, I2 and M2).
/// </summary>
public sealed class LatestRead
{
    private int turn;

    /// <summary>Starts a read and returns its number; also call it to drop whatever read is on its way.</summary>
    public int Start() => ++turn;

    /// <summary>The number of the latest read started.</summary>
    public int Current => turn;

    /// <summary>Whether no read was started (or dropped) after <paramref name="started"/>.</summary>
    public bool IsLatest(int started) => started == turn;
}
