using Otomasyon.Desktop.Pages;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// What the frame around the pages tells people. What the web says too stands there: the notifications
/// (<c>NotificationTexts</c>), the screens and their groups (<c>ScreenCatalog</c>); what the rest of the program says too, in <see cref="ProgramTexts"/>.
/// </summary>
internal static class FrameTexts
{
    public const string Menu = "Menü";

    public const string SearchMenu = "Menüde ara";

    public const string NoSuchScreen = "Bu adda bir ekran yok.";

    public const string NewTab = "Yeni sekme";

    public const string OpenAgain = "Aynısını yeni sekmede aç";

    public const string CloseTab = "Kapat";

    public const string CloseOtherTabs = "Diğerlerini kapat";

    public const string SwitchUser = "Kullanıcı değiştir";

    public const string SignOut = "Çıkış yap";

    /// <summary>While the live connection is up.</summary>
    public const string Connected = "Bağlı";

    /// <summary>Short, as the message beside it needs the room; what it means is in <see cref="PageTexts.Cut"/>.</summary>
    public const string Cut = "Bağlantı kesik";

    public const string Reopen = "Yeniden aç";

    /// <summary>The page keeps its place under this: it may come back, and with it what was typed.</summary>
    public const string NotResponding = "Bu sayfa yanıt vermiyor. Biraz bekleyebilirsiniz. Yeniden açarsanız kaydetmediğiniz bilgiler kaybolur.";

    /// <summary>After the person has come back with others. It goes when they want the page anew, never by itself: what was typed would go with it.</summary>
    public const string OldPermissions = "Yetkileriniz değişti. Bu sayfa eskisini gösteriyor.";

    public const string Refresh = "Sayfayı yenile";

    /// <summary>The button with the name of the person, for a screen reader: the name alone does not say that there is a menu behind it.</summary>
    public static string PersonMenu(string name) => $"{name}, kullanıcı menüsü";

    /// <summary>The card in place of a page that cannot live. The other two problems leave the page where it is.</summary>
    public static (string Title, string Text) Card(TabProblem problem) => problem switch
    {
        // These three are what the program says at its start too, when it finds them then.
        TabProblem.RuntimeMissing => (ProgramTexts.RuntimeMissing, ProgramTexts.RuntimeMissingText),
        TabProblem.RuntimeTooOld => (ProgramTexts.RuntimeTooOld, ProgramTexts.RuntimeTooOldText),
        TabProblem.FolderNotWritable => (ProgramTexts.DataFolder, ProgramTexts.BrowserFolder),
        TabProblem.NotStartedInTime => ("Sayfa zamanında açılmadı",
            "Bilgisayar çok meşgul olabilir. Biraz bekleyip yeniden açın. Yine açılmazsa programı kapatıp açın."),
        TabProblem.NotStarted => ("Sayfa açılamadı",
            "Yeniden açın. Yine açılmazsa programı kapatıp açın. Sorun sürerse yöneticinize başvurun."),
        TabProblem.ProcessEnded => ("Bu sekme beklenmedik biçimde kapandı", PageTexts.TypedIsLost),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "The page stays, and there is no card."),
    };
}
