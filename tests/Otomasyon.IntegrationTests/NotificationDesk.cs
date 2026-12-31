using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.IntegrationTests;

/// <summary>The notifications of one person as the server keeps them, for the tests of the screens: it can fail, wait and be asked what it was asked.</summary>
internal sealed class NotificationDesk : INotificationsClient
{
    public const string Lost = "Sunucuya ulaşılamadı.";

    /// <summary>The newest first.</summary>
    public List<NotificationItem> Items { get; set; } = [];

    /// <summary>Every call, in its order: "summary", "list", "list before 5", "read 7", "read-all 9".</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The calls, by their first word, that get no answer from the server.</summary>
    public HashSet<string> Fails { get; } = [];

    /// <summary>Holds the next answer to a call of this first word, as it was at that moment, until it is let go.</summary>
    public Dictionary<string, TaskCompletionSource> Gates { get; } = [];

    public int Asked(string call) => Calls.Count(c => c == call);

    public static NotificationItem Item(long id, string? done = null, bool read = false, DocumentKind kind = DocumentKind.CustomerOrder) => new(
        id, NotificationKind.UrgentOrder, $"Acil sipariş: SIP-{id:000000} · Yılmaz Makina · 3 ürün", done, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddMinutes(id),
        read, kind, Document(id));

    public static Guid Document(long id) => new((int)id, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    public Task<ApiResult<NotificationPage>> ListAsync(long? before, int take)
    {
        var rows = Items.Where(i => before is null || i.Id < before).ToList();
        return AnswerAsync("list", before is { } id ? $"list before {id}" : "list", new NotificationPage([.. rows.Take(take)], rows.Count > take ? rows[take - 1].Id : null));
    }

    public Task<ApiResult<NotificationSummary>> GetSummaryAsync() =>
        AnswerAsync("summary", "summary", new NotificationSummary(Items.Count(i => !i.Read && i.DoneText is null), Items.Count == 0 ? 0 : Items[0].Id));

    public async Task<ApiResult> ReadAsync(long id)
    {
        var answer = await AnswerAsync("read", $"read {id}", id);
        Mark(answer.Succeeded, i => i.Id == id);
        return answer;
    }

    public async Task<ApiResult> ReadAllAsync(long upTo)
    {
        var answer = await AnswerAsync("read-all", $"read-all {upTo}", upTo);
        Mark(answer.Succeeded, i => i.Id <= upTo);
        return answer;
    }

    private void Mark(bool answered, Func<NotificationItem, bool> which)
    {
        if (answered)
        {
            Items = [.. Items.Select(i => which(i) ? i with { Read = true } : i)];
        }
    }

    private async Task<ApiResult<T>> AnswerAsync<T>(string word, string call, T value)
    {
        Calls.Add(call);
        var fails = Fails.Contains(word);
        if (Gates.Remove(word, out var gate))
        {
            await gate.Task;
        }

        return fails ? ApiResult<T>.Failed([Lost]) : ApiResult<T>.Success(value);
    }
}
