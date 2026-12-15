namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// How many Excel reads and exports run at once in the process (issue 13 fix round): a dry run, a write, an error report
/// or an export each hold a workbook in memory (a 50,000-card file about 270 MB while it is read), and the server is one
/// small machine shared with SQL Server (ADR 0006). A request that finds every slot taken waits a moment, then is told
/// the system is busy. A singleton.
/// </summary>
public sealed class ExcelWorkGate
{
    /// <summary>Excel work running at the same time; the rest wait <see cref="DefaultWait"/>, then get <see cref="BusyMessage"/>.</summary>
    public const int DefaultSlots = 2;

    public const string BusyMessage = "Sistem meşgul, biraz sonra tekrar deneyin.";

    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim slots;
    private readonly TimeSpan wait;

    public ExcelWorkGate()
        : this(DefaultSlots, DefaultWait)
    {
    }

    public ExcelWorkGate(int slots, TimeSpan wait)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slots, 1);
        this.slots = new SemaphoreSlim(slots, slots);
        this.wait = wait;
    }

    /// <summary>A held slot (dispose it to give it back), or null when every slot stayed taken for the wait.</summary>
    public async Task<IDisposable?> EnterAsync(CancellationToken cancellationToken)
    {
        return await slots.WaitAsync(wait, cancellationToken) ? new Slot(slots) : null;
    }

    private sealed class Slot(SemaphoreSlim slots) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
