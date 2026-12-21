using Microsoft.Extensions.Options;

namespace Otomasyon.Api.Live;

/// <summary>
/// The live channel's timings (issue 17, K6 and K8; appsettings section <c>Live</c>). A topic's signals wait
/// <see cref="CoalesceMs"/> to merge, and a topic sends at most every <see cref="MinIntervalMs"/>, or every
/// <see cref="BulkMinIntervalMs"/> while everything waiting is bulk (the opening import). A connection's view of what its
/// user may see is at most <see cref="AccessCacheSeconds"/> old when a message goes out, all of them are read again every
/// <see cref="SweepSeconds"/>, and a connection lives at most <see cref="MaxConnectionHours"/>.
/// </summary>
public sealed class LiveOptions
{
    public const string Section = "Live";

    public int CoalesceMs { get; set; } = 250;

    public int MinIntervalMs { get; set; } = 1000;

    public int BulkMinIntervalMs { get; set; } = 10000;

    public int AccessCacheSeconds { get; set; } = 10;

    public int SweepSeconds { get; set; } = 30;

    public double MaxConnectionHours { get; set; } = 12;

    /// <summary>How many signals may wait for the broadcaster; beyond it a topic's signals merge into one wide signal.</summary>
    public int QueueCapacity { get; set; } = 4096;

    /// <summary>
    /// How long one connection may take to accept a message; a connection that does not (a suspended phone whose socket
    /// stays open) is cut, so it never holds the others (review 17 engine M-3).
    /// </summary>
    public double SendTimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// What is wrong with these settings, one line each naming the setting; empty when they can run. Checked at startup
    /// (review 17 fix round N-3): a zero send timeout would cut every connection on every send, a zero sweep would read
    /// every view on every turn.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        List<string> problems = [];
        void AtLeastZero(string name, double value)
        {
            if (value < 0)
            {
                problems.Add($"{Section}:{name} must not be negative (it is {value}).");
            }
        }

        void AboveZero(string name, double value)
        {
            if (value <= 0)
            {
                problems.Add($"{Section}:{name} must be greater than zero (it is {value}).");
            }
        }

        AtLeastZero(nameof(CoalesceMs), CoalesceMs);
        AtLeastZero(nameof(MinIntervalMs), MinIntervalMs);
        AtLeastZero(nameof(BulkMinIntervalMs), BulkMinIntervalMs);
        AtLeastZero(nameof(AccessCacheSeconds), AccessCacheSeconds);
        AboveZero(nameof(SweepSeconds), SweepSeconds);
        AboveZero(nameof(MaxConnectionHours), MaxConnectionHours);
        AboveZero(nameof(QueueCapacity), QueueCapacity);
        AboveZero(nameof(SendTimeoutSeconds), SendTimeoutSeconds);
        return problems;
    }
}

/// <summary>Stops the server at startup when the <c>Live</c> settings cannot run, naming each wrong one.</summary>
internal sealed class LiveOptionsValidation : IValidateOptions<LiveOptions>
{
    public ValidateOptionsResult Validate(string? name, LiveOptions options) =>
        options.Problems() is { Count: > 0 } problems ? ValidateOptionsResult.Fail(problems) : ValidateOptionsResult.Success;
}
