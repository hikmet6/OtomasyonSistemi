namespace Otomasyon.Modules.Identity.Persistence;

/// <summary>
/// How many wrong passwords came for a user from one approved device (<see cref="DeviceAttempts"/>). A number and a time, never what was
/// typed. An attempt counts already while its password is being looked at; the right one takes the row away.
/// </summary>
internal sealed class WrongPasswordCount
{
    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    public int Count { get; set; }

    /// <summary>When the last one came; from then on runs the time after which all of them are forgotten.</summary>
    public DateTimeOffset LastAt { get; set; }
}
