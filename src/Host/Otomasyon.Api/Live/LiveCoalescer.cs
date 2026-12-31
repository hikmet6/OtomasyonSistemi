using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Api.Live;

/// <summary>Whose signals wait and are paced together: a topic's for everybody, or for one person (<see cref="LiveSignal.OnlyUserId"/>).</summary>
internal readonly record struct LiveLane(LiveTopic Topic, Guid? OnlyUserId)
{
    public static LiveLane Of(LiveSignal signal) => new(signal.Topic, signal.OnlyUserId);
}

/// <summary>
/// Merges and paces the live signals of each topic (issue 17, K8). Pure: the caller gives the time. A topic's waiting
/// signal collects every signal that arrives (ids merge; more than <see cref="LiveWire.MaxIds"/> of a kind make it wide; a
/// signal without locations makes it a signal for every location; differing documents leave none) and is due at
/// <c>max(first arrival + CoalesceMs, last send + interval)</c>, the interval being BulkMinIntervalMs while every merged
/// signal is bulk and MinIntervalMs otherwise. A person's own signals (<see cref="LiveLane"/>) never merge with anybody else's.
/// Nothing is dropped: whatever waits goes with the next send. The settings are
/// read at every use, so a changed pace applies without a restart (review 17 engine M-6). Not thread-safe; the
/// broadcaster's one loop owns it.
/// </summary>
internal sealed class LiveCoalescer(Func<LiveOptions> settings)
{
    private readonly Dictionary<LiveLane, Waiting> waiting = [];
    private readonly Dictionary<LiveLane, DateTimeOffset> lastSent = [];

    /// <summary>Fixed settings (the tests).</summary>
    public LiveCoalescer(LiveOptions options)
        : this(() => options)
    {
    }

    /// <summary>When the earliest waiting signal is due; null when nothing waits.</summary>
    public DateTimeOffset? NextDue => waiting.Count == 0 ? null : waiting.Min(pair => DueOf(pair.Key, pair.Value));

    public void Add(LiveSignal signal, LivePace pace, DateTimeOffset now)
    {
        var lane = LiveLane.Of(signal);
        if (!waiting.TryGetValue(lane, out var entry))
        {
            waiting[lane] = new Waiting(signal, pace == LivePace.Bulk, now);
            return;
        }

        entry.Merge(signal, pace == LivePace.Bulk);
    }

    /// <summary>The signals due at <paramref name="now"/>, merged; they stop waiting and count as sent now.</summary>
    public IReadOnlyList<LiveSignal> Drain(DateTimeOffset now)
    {
        var due = waiting.Where(pair => DueOf(pair.Key, pair.Value) <= now).ToList();
        foreach (var (lane, _) in due)
        {
            waiting.Remove(lane);
            lastSent[lane] = now;
        }

        return [.. due.Select(pair => pair.Value.ToSignal(pair.Key))];
    }

    private DateTimeOffset DueOf(LiveLane lane, Waiting entry)
    {
        var options = settings();
        var due = entry.FirstAt.AddMilliseconds(options.CoalesceMs);
        if (lastSent.TryGetValue(lane, out var sent))
        {
            var paced = sent.AddMilliseconds(entry.Bulk ? options.BulkMinIntervalMs : options.MinIntervalMs);
            if (paced > due)
            {
                due = paced;
            }
        }

        return due;
    }

    /// <summary>One lane's merged signal waiting to go.</summary>
    private sealed class Waiting
    {
        private readonly HashSet<Guid> products = [];
        private readonly HashSet<Guid> bins = [];
        private readonly HashSet<Guid> branches = [];
        private bool everyBranch;
        private bool wide;
        private Guid? document;
        private bool mixedDocuments;

        public Waiting(LiveSignal first, bool bulk, DateTimeOffset at)
        {
            FirstAt = at;
            Bulk = bulk;
            document = first.DocumentId;
            Take(first);
        }

        public DateTimeOffset FirstAt { get; }

        /// <summary>Whether every merged signal is bulk; one normal signal ends the bulk pace.</summary>
        public bool Bulk { get; private set; }

        public void Merge(LiveSignal signal, bool bulk)
        {
            Bulk &= bulk;
            if (signal.DocumentId != document)
            {
                mixedDocuments = true;
            }

            Take(signal);
        }

        public LiveSignal ToSignal(LiveLane lane) => new(
            lane.Topic,
            wide ? [] : [.. products],
            wide ? [] : [.. bins],
            everyBranch ? [] : [.. branches],
            mixedDocuments ? null : document,
            wide)
        {
            OnlyUserId = lane.OnlyUserId,
        };

        private void Take(LiveSignal signal)
        {
            if (signal.BranchIds.Count == 0)
            {
                everyBranch = true;
            }
            else
            {
                branches.UnionWith(signal.BranchIds);
            }

            if (wide || signal.Wide)
            {
                Widen();
                return;
            }

            products.UnionWith(signal.ProductIds);
            bins.UnionWith(signal.BinIds);
            if (products.Count > LiveWire.MaxIds || bins.Count > LiveWire.MaxIds)
            {
                Widen();
            }
        }

        private void Widen()
        {
            wide = true;
            products.Clear();
            bins.Clear();
        }
    }
}
