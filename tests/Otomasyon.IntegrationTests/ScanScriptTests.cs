using System.Text.RegularExpressions;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Tara's camera script (<c>wwwroot/js/scan.js</c>, review 16b platform M1, M2, N4). The camera itself is tried in the
/// browser and on the owner's iPhone; these pin the parts that are easy to undo by accident: a failed start stops only
/// its own camera, a camera that goes away tells the dialog, and the canvas keeps its size between frames. They read the
/// script as text (there is no JS test runner here), so they pin its shape, not its behaviour (fix round N-3).
/// </summary>
public sealed partial class ScanScriptTests
{
    private static readonly string Script = File.ReadAllText(Path.Combine(RepoFiles.WebRoot, "js", "scan.js"));

    [Fact]
    public void A_failed_start_stops_only_its_own_camera()
    {
        var start = Body("export async function start");
        var catchBlock = start[start.IndexOf("} catch (error) {", StringComparison.Ordinal)..];

        Assert.Matches(StopsOnlyMine(), catchBlock);
        Assert.DoesNotMatch(BareStop(), catchBlock);
    }

    [Fact]
    public void A_camera_that_goes_away_tells_the_dialog()
    {
        var watch = Body("function watchForLoss");

        Assert.Contains("addEventListener(\"ended\"", watch, StringComparison.Ordinal);
        Assert.Contains("\"visibilitychange\"", watch, StringComparison.Ordinal);
        Assert.Contains("invokeMethodAsync(\"OnLost\")", watch, StringComparison.Ordinal);
        Assert.Contains("removeEventListener(\"visibilitychange\"", Body("export function stop"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_canvas_is_sized_only_when_the_camera_size_changes()
    {
        var read = Body("async function readFrame");

        Assert.Matches(SizedOnChange(), read);
    }

    [Fact]
    public void The_dotnet_receiver_answers_both_callbacks()
    {
        var scanner = File.ReadAllText(Path.Combine(RepoFiles.Root, "src", "Web", "Otomasyon.Web.Client", "JsBarcodeScanner.cs"));

        Assert.Contains("[JSInvokable(\"OnRead\")]", scanner, StringComparison.Ordinal);
        Assert.Contains("[JSInvokable(\"OnLost\")]", scanner, StringComparison.Ordinal);
    }

    /// <summary>The text of a top-level function, from its head to the next top-level closing brace.</summary>
    private static string Body(string head)
    {
        var from = Script.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"scan.js has no \"{head}\".");
        var to = Script.IndexOf("\n}\n", from, StringComparison.Ordinal);
        return Script[from..(to < 0 ? Script.Length : to)];
    }

    [GeneratedRegex(@"if \(mine === run\) \{\s*stop\(\);\s*\}")]
    private static partial Regex StopsOnlyMine();

    [GeneratedRegex(@"\{\s*stop\(\);\s*return")]
    private static partial Regex BareStop();

    [GeneratedRegex(@"if \(canvas\.width !== video\.videoWidth \|\| canvas\.height !== video\.videoHeight\) \{[^}]*canvas\.width = video\.videoWidth;")]
    private static partial Regex SizedOnChange();
}
