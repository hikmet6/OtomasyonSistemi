using Otomasyon.Api.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The <c>Live</c> settings are checked at startup (issue 17, review 17 fix round N-3): a value that would break every
/// send, or never sweep, stops the server with a message that names the setting. Pure.
/// </summary>
public sealed class LiveOptionsTests
{
    [Fact]
    public void The_defaults_pass()
    {
        Assert.Empty(new LiveOptions().Problems());
        Assert.Equal(5, new LiveOptions().SendTimeoutSeconds);
    }

    [Theory]
    [InlineData(nameof(LiveOptions.SendTimeoutSeconds))]
    [InlineData(nameof(LiveOptions.SweepSeconds))]
    [InlineData(nameof(LiveOptions.MaxConnectionHours))]
    [InlineData(nameof(LiveOptions.QueueCapacity))]
    public void A_value_of_zero_where_one_is_needed_is_named(string setting)
    {
        var options = new LiveOptions();
        typeof(LiveOptions).GetProperty(setting)!.SetValue(options, Convert.ChangeType(0, typeof(LiveOptions).GetProperty(setting)!.PropertyType));

        Assert.Contains(options.Problems(), problem => problem.Contains("Live:" + setting, StringComparison.Ordinal));
    }

    [Fact]
    public void Negative_waits_are_named_and_zero_waits_are_allowed()
    {
        var options = new LiveOptions { CoalesceMs = -1, MinIntervalMs = 0, BulkMinIntervalMs = -5, AccessCacheSeconds = 0 };

        Assert.Equal(2, options.Problems().Count);
        Assert.Contains(options.Problems(), problem => problem.Contains("Live:CoalesceMs", StringComparison.Ordinal));
        Assert.Contains(options.Problems(), problem => problem.Contains("Live:BulkMinIntervalMs", StringComparison.Ordinal));
    }

    [Fact]
    public void The_app_settings_list_the_send_timeout_with_the_other_live_defaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var live = json.RootElement.GetProperty("Live");

        Assert.Equal(5, live.GetProperty("SendTimeoutSeconds").GetDouble());
    }
}
