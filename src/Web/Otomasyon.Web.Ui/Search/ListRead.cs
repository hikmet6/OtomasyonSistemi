using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Search;

/// <summary>What a list shows of an answer.</summary>
public static class ListRead
{
    /// <summary>
    /// The rows, and what the page says when they did not come. A list read again (after a window, a change) keeps the
    /// <paramref name="shown"/> rows then, and the page says that they are the ones of before; a new question (a filter, a
    /// search) has none to keep.
    /// </summary>
    public static (List<T> Rows, string? Error) Of<T>(ApiResult<IReadOnlyList<T>> result, List<T> shown) =>
        result.Succeeded ? ([.. result.Value!], null)
        : shown.Count == 0 ? ([], result.ErrorText)
        : (shown, Kept(result));

    public static string Kept(ApiResult failure) => $"Liste yeniden okunamadı; önceki hali gösteriliyor. {failure.ErrorText}";
}
