using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tests.Logging;

namespace Otomasyon.Desktop.Tests.Start;

public sealed class StartOptionsTests
{
    [Fact]
    public void Started_as_usual_it_has_nothing_to_say()
    {
        var options = StartOptions.Read([]);

        Assert.Null(options.DataFolder);
        Assert.Empty(options.Ignored);
    }

    [Fact]
    public void The_folder_behind_the_word_is_the_data_folder()
    {
        var options = StartOptions.Read(["--veri", @"C:\Deneme Verisi"]);

        Assert.Equal(@"C:\Deneme Verisi", options.DataFolder);
        Assert.Empty(options.Ignored);
    }

    [Fact]
    public void A_relative_folder_counts_from_the_current_one() =>
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "deneme"), StartOptions.Read(["--veri", @".\x\..\deneme"]).DataFolder);

    [Theory]
    [InlineData("--veri")]
    [InlineData("--veri", "")]
    [InlineData("--VERI", @"C:\x")]
    [InlineData(@"--veri=C:\x")]
    [InlineData("--sunucu", "http://localhost")]
    public void Words_it_does_not_know_are_ignored(params string[] arguments)
    {
        var options = StartOptions.Read(arguments);

        Assert.Null(options.DataFolder);
        Assert.Equal(arguments, options.Ignored);
    }

    [Fact]
    public void Unknown_words_around_the_folder_do_not_hide_it()
    {
        var options = StartOptions.Read(["-x", "--veri", @"C:\x", "son"]);

        Assert.Equal(@"C:\x", options.DataFolder);
        Assert.Equal(["-x", "son"], options.Ignored);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Started_again_it_works_in_the_same_folder_and_only_then_stays_behind(bool staysBehind)
    {
        // It has restarted by itself once already.
        var options = StartOptions.Read(["--arkada", "--veri", @"C:\Deneme Verisi", "son"]);
        Assert.True(options.StaysBehind);

        var again = StartOptions.Read(options.ForRestart(staysBehind));

        Assert.Equal((@"C:\Deneme Verisi", staysBehind), (again.DataFolder, again.StaysBehind));
        Assert.Empty(again.Ignored);
        Assert.Equal(staysBehind ? ["--arkada"] : [], StartOptions.Read([]).ForRestart(staysBehind));
    }

    [Fact]
    public void What_was_ignored_is_named_in_the_log()
    {
        var logger = new RecordingLogger<StartOptions>();

        StartOptions.Read(["-x", "son"]).LogIgnored(logger);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("-x son", entry.Message);
    }

    [Fact]
    public void Without_unknown_words_the_log_gets_nothing()
    {
        var logger = new RecordingLogger<StartOptions>();

        StartOptions.Read(["--veri", @"C:\x"]).LogIgnored(logger);

        Assert.Empty(logger.Entries);
    }
}
