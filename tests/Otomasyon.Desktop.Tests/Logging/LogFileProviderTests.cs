using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>What stands in the log.</summary>
public sealed class LogFileProviderTests : IDisposable
{
    private readonly TempFolder temp = new();
    private readonly ManualClock clock = new();
    private readonly LogFileProvider log;
    private readonly ILogger logger;

    public LogFileProviderTests()
    {
        log = new LogFileProvider(temp.Of("Gunluk"), clock);
        logger = log.CreateLogger("Otomasyon.Deneme");
    }

    private string Today => temp.Of("Gunluk", "2027-01-01.log");

    public void Dispose()
    {
        log.Dispose();
        temp.Dispose();
    }

    [Fact]
    public void An_entry_is_a_line_with_local_time_level_category_and_words_in_the_file_of_its_day()
    {
        logger.LogError("Fiş {No} yazılamadı: ğüşiöçİ", 42);
        log.WriteOut();

        // Whole, so that no mark of the encoding stands before it either.
        Assert.Equal("2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Fiş 42 yazılamadı: ğüşiöçİ\r\n"u8.ToArray(), LogReader.Bytes(Today));
    }

    [Fact]
    public void The_exception_stands_below_its_entry_set_in()
    {
        logger.LogWarning(new InvalidOperationException("dış\nikinci satır", new IOException("iç")), "Olmadı");
        log.WriteOut();

        var lines = LogReader.Lines(Today);
        Assert.Equal("2027-01-01 15:20:01.123 Warning Otomasyon.Deneme: Olmadı", lines[0]);
        Assert.Equal("    System.InvalidOperationException: dış", lines[1]);
        Assert.Equal("    ikinci satır", lines[2]);
        Assert.Contains("System.IO.IOException: iç", lines[3], StringComparison.Ordinal);
        Assert.All(lines[1..], line => Assert.StartsWith("    ", line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("bir\r\niki")]
    [InlineData("bir\niki")]
    [InlineData("bir\riki")]
    [InlineData("bir\u2028iki")]
    public void Words_of_several_lines_are_one_line(string words)
    {
        logger.Log(LogLevel.Information, default, words, null, (state, _) => state);
        log.WriteOut();

        Assert.Equal(["2027-01-01 15:20:01.123 Information Otomasyon.Deneme: bir iki"], LogReader.Lines(Today));
    }

    [Theory]
    [InlineData("Authorization: Bearer gizli.abc-1_2+3/4==", "Authorization: Bearer ***")]
    [InlineData("authorization: bearer  gizli, sonra", "authorization: bearer  ***, sonra")]
    [InlineData("Bearer: gizli", "Bearer: ***")]
    [InlineData("Bearer%20gizli%20sonra", "Bearer%20***%20sonra")]
    [InlineData("{\"deviceToken\":\"gizli\",\"user\":1}", "{\"deviceToken\":\"***\",\"user\":1}")]
    [InlineData("{\"deviceToken\" : \"gizli\"}", "{\"deviceToken\" : \"***\"}")]
    [InlineData("{\\\"deviceToken\\\":\\\"gizli\\\"}", "{\\\"deviceToken\\\":\\\"***\\\"}")]
    [InlineData(@"{\u0022deviceToken\u0022:\u0022gizli\u0022}", @"{\u0022deviceToken\u0022:\u0022***\u0022}")]
    [InlineData("%7B%22deviceToken%22%3A%22gizli%22%7D", "%7B%22deviceToken%22%3A%22***%22%7D")]
    [InlineData("{\"accessToken\":\"gizli\",\"deviceToken\":\"gizli\"}", "{\"accessToken\":\"***\",\"deviceToken\":\"***\"}")]
    [InlineData("DesktopLoginResponse { AccessToken = gizli, DeviceToken = gizli, User = a }", "DesktopLoginResponse { AccessToken = ***, DeviceToken = ***, User = a }")]
    [InlineData("?devicetoken=gizli&x=1", "?devicetoken=***&x=1")]
    [InlineData("?access_token=gizli-1_2&x=1", "?access_token=***&x=1")]
    [InlineData("DEVICETOKEN gizli", "DEVICETOKEN ***")]
    [InlineData("[deviceToken, gizli] (deviceToken, gizli)", "[deviceToken, ***] (deviceToken, ***)")]
    [InlineData("deviceToken -> gizli, deviceToken == gizli", "deviceToken -> ***, deviceToken == ***")]
    [InlineData("_deviceToken = gizli, newDeviceToken = gizli", "_deviceToken = ***, newDeviceToken = ***")]
    [InlineData("DeviceTokenFile opened, LoginProblem.DeviceTokens: 3", "DeviceTokenFile opened, LoginProblem.DeviceTokens: 3")]
    public void A_token_somebody_gave_it_all_the_same_is_taken_out(string given, string written)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            logger.Log(LogLevel.Information, default, given, null, (state, _) => state);
            logger.LogError(new InvalidOperationException(given), "Olmadı");
            log.WriteOut();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        var lines = LogReader.Lines(Today);
        Assert.EndsWith($": {written}", lines[0], StringComparison.Ordinal);
        Assert.EndsWith($": {written}", lines[2], StringComparison.Ordinal);
        Assert.DoesNotContain("gizli", LogReader.Text(Today), StringComparison.Ordinal);
    }

    /// <summary>Nothing of it is a token, and it was looked through again from each of its blanks.</summary>
    [Fact]
    public void A_long_text_does_not_hold_the_log_up()
    {
        var blanks = new string(' ', 50_000);
        logger.LogInformation("{Long}", $"deviceToken{blanks}; Bearer{blanks};");
        log.WriteOut();

        Assert.Single(LogReader.Lines(Today));
    }

    [Fact]
    public void What_comes_again_and_again_is_written_once_and_counted()
    {
        for (var i = 0; i < 1000; i++)
        {
            logger.LogError(new InvalidOperationException("hep aynı"), "Çizilemedi");
        }

        clock.Advance(TimeSpan.FromSeconds(2));
        logger.LogError(new InvalidOperationException("hep aynı"), "Çizilemedi");
        logger.LogInformation("Başka bir şey");
        log.WriteOut();

        Assert.Equal(
            [
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Çizilemedi",
                "    System.InvalidOperationException: hep aynı",
                "2027-01-01 15:20:03.123 (the entry above came 1000 times more)",
                "2027-01-01 15:20:03.123 Information Otomasyon.Deneme: Başka bir şey",
            ],
            LogReader.Lines(Today));
    }

    /// <summary>A fault that never stops would otherwise never be counted in the file either, and the log would say that all is well again.</summary>
    [Fact]
    public async Task What_goes_on_is_counted_every_minute()
    {
        for (var minute = 0; minute < 2; minute++)
        {
            logger.LogError("Hep aynı");
            logger.LogError("Hep aynı");
            await WaitUntilAsync(() => clock.Waiting == 1 && LogReader.Lines(Today).Length == 1 + minute);

            clock.Advance(TimeSpan.FromMinutes(1));
            await LogReader.WaitForAsync(Today, lines => lines.Length == 2 + minute);
        }

        Assert.Equal(
            [
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Hep aynı",
                "2027-01-01 15:20:01.123 (the entry above came 1 times more)",
                "2027-01-01 15:21:01.123 (the entry above came 2 times more)",
            ],
            LogReader.Lines(Today));
    }

    [Fact]
    public void What_only_looks_alike_is_written()
    {
        logger.LogError("Aynı");
        logger.LogWarning("Aynı");
        log.CreateLogger("Başka").LogWarning("Aynı");
        log.CreateLogger("Başka").LogWarning(new IOException("bir"), "Aynı");
        log.CreateLogger("Başka").LogWarning(new IOException("iki"), "Aynı");
        logger.LogError("Aynı");
        log.WriteOut();

        Assert.Equal(6, LogReader.Lines(Today).Count(line => line.EndsWith(": Aynı", StringComparison.Ordinal)));
        Assert.DoesNotContain("times more", LogReader.Text(Today), StringComparison.Ordinal);
    }

    [Fact]
    public void Over_midnight_a_new_file_begins_and_can_be_read_alone()
    {
        logger.LogError("Hep aynı");
        logger.LogError("Hep aynı");
        clock.Advance(TimeSpan.FromHours(9));
        logger.LogError("Hep aynı");
        log.WriteOut();

        Assert.Equal(
            ["2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Hep aynı", "2027-01-01 15:20:01.123 (the entry above came 1 times more)"],
            LogReader.Lines(Today));
        Assert.Equal(["2027-01-02 00:20:01.123 Error Otomasyon.Deneme: Hep aynı"], LogReader.Lines(temp.Of("Gunluk", "2027-01-02.log")));
    }

    [Fact]
    public void Under_another_calendar_and_another_way_to_write_numbers_the_file_has_the_same_name()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            logger.LogInformation("Deneme");
            log.WriteOut();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        Assert.StartsWith("2027-01-01 15:20:01.123 Information", LogReader.Text(Today), StringComparison.Ordinal);
    }

    /// <summary>What a provider throws comes out at the one who logged.</summary>
    [Fact]
    public void Nothing_that_is_given_to_it_makes_it_throw()
    {
        logger.Log<object?>(LogLevel.Error, default, null, null, (state, _) => state!.ToString()!);
        logger.Log<object?>(LogLevel.Error, default, null, null, (_, _) => null!);
        logger.LogError(new Speechless(), "Sözsüz");
        logger.LogError("Sonra");
        log.WriteOut();

        Assert.Equal(
            [
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: (System.NullReferenceException while the message was put into words)",
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: ",
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Sözsüz",
                "    Otomasyon.Desktop.Tests.Logging.LogFileProviderTests+Speechless (System.NotSupportedException while it was put into words)",
                "2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Sonra",
            ],
            LogReader.Lines(Today));
    }

    [Fact]
    public void One_entry_alone_cannot_fill_the_log()
    {
        logger.LogError("{Long}", new string('x', 1_000_000));
        logger.LogError("Sonra");
        log.WriteOut();

        var lines = LogReader.Lines(Today);
        Assert.Equal(2, lines.Length);
        Assert.InRange(lines[0].Length, 200_000, 200_100);
        Assert.Contains("(cut: it had 1000", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Its_end_writes_what_waits_and_what_comes_later_is_ignored()
    {
        logger.LogError("Hep aynı");
        logger.LogError("Hep aynı");
        log.Dispose();
        logger.LogError("Geç kaldı");
        log.WriteOut();
        log.Dispose();

        Assert.Equal(
            ["2027-01-01 15:20:01.123 Error Otomasyon.Deneme: Hep aynı", "2027-01-01 15:20:01.123 (the entry above came 1 times more)"],
            LogReader.Lines(Today));
    }

    [Fact]
    public void Without_a_word_there_is_no_file()
    {
        log.WriteOut();
        log.Dispose();

        Assert.False(Directory.Exists(temp.Of("Gunluk")));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(10, late.Token);
        }
    }

    private sealed class Speechless : Exception
    {
        public override string ToString() => throw new NotSupportedException();
    }
}
