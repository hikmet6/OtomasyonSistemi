namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>The page in a tab as the tab sees it.</summary>
public interface ITabPage
{
    /// <summary>Asks the question of a page with changes nobody saved; yes at once without any.</summary>
    Task<bool> MayLeaveAsync();

    void GoTo(string address);
}
