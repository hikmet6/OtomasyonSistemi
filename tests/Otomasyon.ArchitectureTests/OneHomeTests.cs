using System.Text.RegularExpressions;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// Rules that were written out in many places and have one home now (SOLID-01, SOLID-05): a new copy of one is a violation.
/// The first two name the file the rule lives in, so a scan that finds nothing any more fails too.
/// </summary>
public sealed partial class OneHomeTests
{
    [Fact]
    public void The_SQL_error_numbers_are_compared_only_in_SqlErrors() =>
        Assert.Equal(["src/BuildingBlocks/Otomasyon.Infrastructure/Persistence/SqlErrors.cs"], Naming("src", SqlErrorNumber()));

    [Fact]
    public void The_time_zone_of_Istanbul_is_looked_up_only_in_IstanbulTime() =>
        Assert.Equal(["src/BuildingBlocks/Otomasyon.SharedKernel/IstanbulTime.cs"], Naming("src", IstanbulZone()));

    /// <summary>
    /// Every moment and every "today" the screens show is Istanbul's, whatever the clock of the device says (SOLID-10, E-bug-4): two
    /// screens never give one event two times. A device in Turkey shows the same either way, so no test of a screen would notice.
    /// </summary>
    [Fact]
    public void No_screen_reads_the_time_zone_of_the_device()
    {
        Assert.NotEmpty(Files("src/Web"));
        Assert.Empty(Naming("src/Web", DeviceClock()));
    }

    /// <summary>The stock engine is below the documents: they call it, and it knows none of their services.</summary>
    [Fact]
    public void The_stock_engine_names_no_order_or_transfer_service()
    {
        const string stock = "src/Modules/Inventory/Otomasyon.Modules.Inventory/Stock";

        Assert.NotEmpty(Files(stock));
        Assert.Empty(Naming(stock, DocumentService()));
    }

    /// <summary>The files below a folder whose text the pattern matches, comments included.</summary>
    private static List<string> Naming(string folder, Regex pattern) =>
        [.. Files(folder)
            .Where(path => pattern.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    private static IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, folder), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"));

    /// <summary>
    /// A unique index (2601), a unique constraint (2627) or a foreign key or check (547), in any way C# can compare it: the bare
    /// number, so a named constant or a <c>case</c> is found too.
    /// </summary>
    [GeneratedRegex(@"\b(2601|2627|547)\b")]
    private static partial Regex SqlErrorNumber();

    /// <summary>The zone by either of its names; Windows has the second.</summary>
    [GeneratedRegex("Europe/Istanbul|Turkey Standard Time")]
    private static partial Regex IstanbulZone();

    [GeneratedRegex(@"\b(ToLocalTime|LocalDateTime|GetLocalNow|TimeZoneInfo\.Local|DateTime\.(Now|Today)|DateTimeOffset\.Now)\b")]
    private static partial Regex DeviceClock();

    [GeneratedRegex(@"\b(CustomerOrderService|OrderReader|TransferService)\b")]
    private static partial Regex DocumentService();
}
