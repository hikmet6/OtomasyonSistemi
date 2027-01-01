using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// What the frame around the pages tells people. What the web says too stands there: the connection (<c>LiveTexts</c>), the notifications
/// (<c>NotificationTexts</c>), the screens and their groups (<c>ScreenCatalog</c>).
/// </summary>
internal static class FrameTexts
{
    public const string Program = "Otomasyon";

    public const string Menu = "Menü";

    public const string SearchMenu = "Menüde ara";

    public const string NoSuchScreen = "Bu adda bir ekran yok.";

    public const string Tasks = "Görevler";

    public const string NewTab = "Yeni sekme";

    public const string OpenAgain = "Aynısını yeni sekmede aç";

    public const string CloseTab = "Kapat";

    public const string CloseOtherTabs = "Diğerlerini kapat";

    public const string SwitchUser = "Kullanıcı değiştir";

    public const string Settings = "Ayarlar";

    public const string SignOut = "Çıkış yap";

    /// <summary>While the live connection is up; when it is cut the words are the web's.</summary>
    public const string Connected = "Bağlı";

    public const string Reopen = "Yeniden aç";

    /// <summary>The page keeps its place under this: it may come back, and with it what was typed.</summary>
    public const string NotResponding = "Bu sayfa yanıt vermiyor. Biraz bekleyebilirsiniz. Yeniden açarsanız kaydetmediğiniz bilgiler kaybolur.";

    private const string CannotOpen = "Sayfalar açılamıyor";

    public static string Version(string version) => $"Sürüm {version}";

    /// <summary>The button with the name of the person, for a screen reader: the name alone does not say that there is a menu behind it.</summary>
    public static string PersonMenu(string name) => $"{name}, kullanıcı menüsü";

    /// <summary>The card in place of a page that cannot live. The other two problems leave the page where it is.</summary>
    public static (string Title, string Text) Card(TabProblem problem) => problem switch
    {
        TabProblem.RuntimeMissing => (CannotOpen,
            "Program, sayfaları Microsoft Edge WebView2 Runtime ile gösterir; bu bilgisayarda o yok. Yöneticinizden kurmasını isteyin, sonra yeniden açın."),
        TabProblem.RuntimeTooOld => (CannotOpen,
            "Program, sayfaları Microsoft Edge WebView2 Runtime ile gösterir; bu bilgisayardaki çok eski. Yöneticinizden güncellemesini isteyin, sonra yeniden açın."),
        TabProblem.FolderNotWritable => (CannotOpen,
            "Program kendi klasörüne yazamıyor. Diskte boş yer olup olmadığına bakın. Yer varsa yöneticinize başvurun."),
        TabProblem.NotStartedInTime => ("Sayfa zamanında açılmadı",
            "Bilgisayar çok meşgul olabilir. Biraz bekleyip yeniden açın. Yine açılmazsa programı kapatıp açın."),
        TabProblem.NotStarted => ("Sayfa açılamadı",
            "Yeniden açın. Yine açılmazsa programı kapatıp açın. Sorun sürerse yöneticinize başvurun."),
        TabProblem.ProcessEnded => ("Bu sekme beklenmedik biçimde kapandı.", PageTexts.TypedIsLost),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "The page stays, and there is no card."),
    };
}
