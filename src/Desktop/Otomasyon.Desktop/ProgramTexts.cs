namespace Otomasyon.Desktop;

/// <summary>
/// What the windows around the workspaces say: signing in, the server, settings, errors, closing. Refusals of a sign-in and of an address are the words of
/// <see cref="Web.Ui.Auth.LoginTexts"/> and <see cref="Core.DesktopTexts"/>.
/// </summary>
internal static class ProgramTexts
{
    public const string Cancel = "Vazgeç";

    public const string TryAgain = "Yeniden dene";

    public const string Asking = "Sunucuya soruluyor…";

    /// <summary>In the status line, until slice 07 writes the files of the desktop app.</summary>
    public const string NoDownloads = "Masaüstü uygulaması henüz dosya kaydedemiyor ve açamıyor. Bu dosyayı web uygulamasından alın.";

    // Signing in.
    public const string SignIn = "Giriş";

    public const string ChooseName = "Adınızı seçin.";

    public const string OtherUser = "Başka kullanıcı";

    public const string RemoveName = "Listeden kaldır";

    public const string CloseWorkspace = "Çalışma alanını kapat";

    public const string UserName = "Kullanıcı adı";

    public const string Password = "Şifre";

    public const string DoSignIn = "Giriş yap";

    public const string Back = "Geri";

    public const string CapsLock = "Caps Lock açık.";

    public const string NameMissing = "Kullanıcı adı gerekli.";

    public const string PasswordMissing = "Şifre gerekli.";

    public const string SessionEnded = "Oturumunuz sona erdi";

    public const string SessionEndedText = "Şifrenizi girin; sekmeleriniz bıraktığınız gibi duruyor.";

    public const string NotSignedIn = "Giriş yapılamadı";

    public const string CloseWorkspaceQuestion = "Çalışma alanı kapatılsın mı?";

    public const string WorkspaceIsLost = "Açık sekmeleri kapanır, kaydedilmemiş bilgiler kaybolur.";

    public const string Close = "Kapat";

    public const string ServerAddress = "Sunucu adresi";

    public const string Settings = "Ayarlar";

    // The computer that waits for its approval.
    public const string NameForAdministrator = "Yöneticinizin göreceği ad";

    public const string PlaceOfApproval = "Onaylanacağı yer";

    public const string WhereApproved = "Web uygulaması, Cihazlar ekranı, “Onay bekleyenler”";

    public const string ApprovedTryAgain = "Onaylandı, yeniden dene";

    public const string SignInAsOther = "Başka kullanıcıyla giriş";

    /// <summary>So that one sees that a try that failed again was made.</summary>
    public static string LastTry(DateTime time) => $"Son deneme: {time:HH:mm:ss}";

    /// <summary>What somebody has open. One tab is "Ana Sayfa", which is always there: then only that the workspace is open.</summary>
    public static string Open(int tabs) => tabs > 1 ? $"{tabs} sekmesi açık" : "Çalışma alanı açık";

    /// <summary>For a screen reader: whose row it is, and what the button in it does.</summary>
    public static string Of(string name, string what) => $"{name}: {what}";
}
