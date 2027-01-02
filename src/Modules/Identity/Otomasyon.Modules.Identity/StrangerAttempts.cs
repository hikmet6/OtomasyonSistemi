using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Identity;

/// <summary>
/// Passwords tried from a browser that is no approved device of the user (T1-18). They are counted here and not on the user, so
/// somebody on the internet who knows a name cannot lock its owner out of the approved devices; those have counts of their own
/// (<see cref="DeviceAttempts"/>). Counted per name and place, and per name over all places for whoever has many addresses, also for a name
/// nobody has, so the answer does not tell which names exist. Kept in memory: a restart forgets it, and it needs no write a stranger can cause.
/// </summary>
internal sealed class StrangerAttempts(TimeProvider clock, IOptions<IdentityOptions> identity)
{
    /// <summary>
    /// Wrong ones for one name over all places; keeps guessing with many addresses slow and only new browsers can feel it. Together with
    /// <see cref="DeviceAttempts.PerUser"/> on the approved devices it makes the 55 that can be guessed for one user. The time runs from the
    /// first one, so around the end of one time and the beginning of the next up to twice 35 can come close together.
    /// </summary>
    public const int PerName = 35;

    /// <summary>
    /// The one text under which all spellings of a name are counted that the application takes for the same: letter case, the four Turkish
    /// i, blanks around it. Made of the typed name alone, so a count does not tell whether the name exists.
    /// </summary>
    public static string KeyOf(string name) => CodeNormalizer.UpperTrimmed(name.Normalize());

    private readonly Lock gate = new();
    private readonly Dictionary<(string Name, string? Network), (int Count, DateTimeOffset Ends)> counted = [];
    private DateTimeOffset nextClean = clock.GetUtcNow() + identity.Value.Lockout.DefaultLockoutTimeSpan;

    /// <summary>
    /// How many more may follow this attempt, or null when it may not be made. It counts before the password is looked at, so many
    /// sent at once are no way around the limit; <see cref="Succeeded"/> takes it back.
    /// </summary>
    public int? Start(string name, string network)
    {
        name = KeyOf(name);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            Clean(now);
            var left = Math.Min(identity.Value.Lockout.MaxFailedAccessAttempts - CountOf((name, network), now), PerName - CountOf((name, null), now)) - 1;
            if (left < 0)
            {
                return null;
            }

            Add((name, network), 1, now);
            Add((name, null), 1, now);
            return left;
        }
    }

    /// <summary>The password was right: whoever knows it is no guesser, however often they come back to see whether the device is approved.</summary>
    public void Succeeded(string name, string network)
    {
        name = KeyOf(name);
        lock (gate)
        {
            counted.Remove((name, network));
            Add((name, null), -1, clock.GetUtcNow());
        }
    }

    /// <summary>For a user who was given a new password.</summary>
    public void Forget(string name)
    {
        name = KeyOf(name);
        lock (gate)
        {
            foreach (var key in counted.Keys.Where(k => k.Name == name).ToList())
            {
                counted.Remove(key);
            }
        }
    }

    private int CountOf((string, string?) key, DateTimeOffset now) => counted.TryGetValue(key, out var seen) && seen.Ends > now ? seen.Count : 0;

    /// <summary>The time runs from the first attempt, so going on does not make it longer.</summary>
    private void Add((string, string?) key, int change, DateTimeOffset now) =>
        counted[key] = counted.TryGetValue(key, out var seen) && seen.Ends > now
            ? (seen.Count + change, seen.Ends)
            : (Math.Max(change, 0), now + identity.Value.Lockout.DefaultLockoutTimeSpan);

    private void Clean(DateTimeOffset now)
    {
        if (now < nextClean)
        {
            return;
        }

        nextClean = now + identity.Value.Lockout.DefaultLockoutTimeSpan;
        foreach (var key in counted.Where(c => c.Value.Ends <= now).Select(c => c.Key).ToList())
        {
            counted.Remove(key);
        }
    }
}
