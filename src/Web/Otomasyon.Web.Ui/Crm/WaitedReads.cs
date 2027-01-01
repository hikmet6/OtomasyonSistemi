using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>
/// The reads something in the quote editor waits for. Whatever becomes of one, the waiting ends: no answer in time and one that
/// breaks are answers that failed, and the user can give up all of them at once.
/// </summary>
public sealed class WaitedReads(TimeProvider clock)
{
    /// <summary>What is read here is a convenience: without it the user writes the line by hand.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private CancellationTokenSource source = new();
    private int count;

    public bool Any => count > 0;

    /// <summary>Begins to wait, until <see cref="End"/>; the token is cancelled when the user gives up.</summary>
    public CancellationToken Start()
    {
        count++;
        return source.Token;
    }

    public void End(CancellationToken wait)
    {
        if (wait == source.Token)
        {
            count--;
        }
    }

    public void GiveUp()
    {
        var before = source;
        (source, count) = (new(), 0);
        before.Cancel();
    }

    public async Task<ApiResult<T>> ReadAsync<T>(Func<Task<ApiResult<T>>> read, CancellationToken wait)
    {
        try
        {
            return await read().WaitAsync(Limit, clock, wait);
        }
        catch (TimeoutException)
        {
            return ApiResult<T>.Failed(["Sunucudan zamanında cevap gelmedi; yeniden deneyin."]);
        }
        catch (Exception) // Nobody asks for the answer once the user gave up.
        {
            return ApiResult<T>.Failed(["Sunucunun cevabı okunamadı; yeniden deneyin."]);
        }
    }
}
