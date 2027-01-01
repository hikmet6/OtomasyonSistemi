namespace Otomasyon.Desktop.Look;

/// <summary>The words the parts of the look bring along themselves; all others are given to them.</summary>
public static class LookTexts
{
    public const string CloseTab = "Sekmeyi kapat";

    /// <summary>The name of the strip for a screen reader.</summary>
    public const string Tabs = "Sekmeler";

    /// <summary>For a screen reader too: what opens and closes a row of a tree.</summary>
    public const string OpenOrClose = "Aç ya da kapat";

    public const string Cut = "Kes";

    public const string Copy = "Kopyala";

    public const string Paste = "Yapıştır";

    public static string Starting(string tab) => $"{tab}, açılıyor";

    public static string Broken(string tab) => $"{tab}, çalışmıyor";
}
