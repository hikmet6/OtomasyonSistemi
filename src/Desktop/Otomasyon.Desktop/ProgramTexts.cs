namespace Otomasyon.Desktop;

/// <summary>
/// What the windows around the workspaces say: signing in, the server, settings, errors, closing. Refusals of a sign-in and of an address are the words of
/// <see cref="Web.Ui.Auth.LoginTexts"/> and <see cref="Core.DesktopTexts"/>.
/// </summary>
internal static class ProgramTexts
{
    /// <summary>The title of the main window, whatever is open in it.</summary>
    public const string Name = "Otomasyon";

    public const string Cancel = "Vazgeç";

    public const string TryAgain = "Yeniden dene";

    public const string Asking = "Sunucuya soruluyor…";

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

    public const string ServerChanged = "Sunucu değişti. Şifrenizi yeniden girin.";

    public const string PasswordForgotten = "Girdiğiniz şifre, güvenliğiniz için 5 dakika sonra unutuldu. Yeniden girin.";

    public const string NotSignedIn = "Giriş yapılamadı";

    public const string CloseWorkspaceQuestion = "Çalışma alanı kapatılsın mı?";

    public const string WorkspaceIsLost = "Açık sekmeleri kapanır, kaydedilmemiş bilgiler kaybolur.";

    public const string Close = "Kapat";

    public const string ServerAddress = "Sunucu adresi";

    public const string Settings = "Ayarlar";

    // The computer that waits for its approval.
    /// <summary>Not the web's sentence: that one says to sign in again, and here nobody types the password a second time.</summary>
    public const string WaitingForApproval =
        "Bu bilgisayar ilk kez kullanılıyor ve yönetici onayı bekliyor. Yöneticiniz onayladıktan sonra aşağıdaki düğmeye basın; 5 dakika içinde şifreniz yeniden sorulmaz.";

    public const string NameForAdministrator = "Yöneticinizin göreceği ad";

    public const string PlaceOfApproval = "Onaylanacağı yer";

    public const string WhereApproved = "Web uygulaması, Cihazlar ekranı, “Onay bekleyenler”";

    public const string ApprovedTryAgain = "Onaylandı, yeniden dene";

    public const string SignInAsOther = "Başka kullanıcıyla giriş";

    // The server.
    public const string ServerText = "Otomasyon sunucunuzun adresini yazın. Bilmiyorsanız yöneticinize sorun.";

    public const string Connect = "Bağlan";

    public const string ChangeServerQuestion = "Sunucu değiştirilsin mi?";

    public const string ChangeServer = "Değiştir";

    public const string AnswerFirst = "Sunucu değiştirilmedi. Önce açık sekmedeki soruyu yanıtlayın, sonra yeniden deneyin.";

    // The settings.
    public const string Server = "Sunucu";

    public const string People = "Kişiler";

    public const string PeopleText = "Bu bilgisayarda giriş yapmış kişiler. Adları giriş ekranında seçilir.";

    public const string NobodyKnown = "Hatırlanan kimse yok.";

    public const string WorkspaceOpen = "Çalışma alanı açık";

    public const string ThisComputer = "Bu bilgisayar";

    public const string WhyForget =
        "Bu bilgisayarı kullanan biri işten ayrıldıysa bilgisayarın kaydını unutturun. Ardından ilk girişte bir yöneticinin bu bilgisayarı yeniden onaylaması gerekir.";

    public const string ForgetComputer = "Bu bilgisayarın kaydını unut";

    public const string ForgetQuestion = "Kayıt unutulsun mu?";

    public const string ForgetText = "Bir sonraki girişte bir yöneticinin bu bilgisayarı yeniden onaylaması gerekir. O zamana kadar burada kimse giriş yapamaz.";

    public const string DoForget = "Unut";

    public const string ComputerForgotten = "Kayıt silindi. Bir sonraki girişte yönetici onayı gerekir.";

    public const string ComputerNotForgotten = "Kayıt silinemedi; bilgisayar kayıtlı kaldı. Biraz sonra yeniden deneyin.";

    public const string Program = "Program";

    public const string LogText = "Bir sorun olduğunda yardım eden kişi günlük dosyalarını isteyebilir.";

    public const string OpenLog = "Günlük klasörünü aç";

    // What the program cannot work without.
    public const string DataFolder = "Veri klasörü kullanılamıyor";

    public const string FolderNoRight = "Windows, programın verilerini tuttuğu klasöre yazmaya izin vermiyor. Yöneticinizden bu klasör için yazma izni isteyin, sonra yeniden deneyin.";

    public const string FolderDiskFull = "Programın verilerini tuttuğu diskte yer kalmadı. Diskte yer açın, sonra yeniden deneyin.";

    public const string FolderNotThere = "Programın verilerini tuttuğu klasör açılamıyor. Klasörün bulunduğu diskin bağlı olduğunu kontrol edin, sonra yeniden deneyin.";

    public const string BrowserFolder = "Ekranları gösteren WebView2 kendi klasörüne yazamıyor. Diskte yer olduğunu ve klasöre yazma izni bulunduğunu kontrol edin, sonra yeniden deneyin.";

    public const string RuntimeMissing = "Microsoft WebView2 kurulu değil";

    public const string RuntimeMissingText =
        "Otomasyon, ekranlarını Microsoft’un ücretsiz WebView2 bileşeniyle gösterir; bu bilgisayarda yok. Microsoft’un sayfasından “Evergreen Bootstrapper” dosyasını indirip kurun, sonra yeniden deneyin.";

    public const string RuntimeTooOld = "Microsoft WebView2 çok eski";

    public const string RuntimeTooOldText =
        "Otomasyon’un ekranları bu bilgisayardaki WebView2 sürümüyle çalışmaz. Microsoft’un sayfasından “Evergreen Bootstrapper” dosyasını indirip kurun, sonra yeniden deneyin.";

    public const string ToMicrosoft = "Microsoft’un sayfasını aç";

    public const string BrowserNotStarted = "WebView2 başlatılamadı";

    public const string BrowserNotStartedText =
        "Ekranları gösteren Microsoft WebView2 başlamadı. Yeniden deneyin; olmazsa bilgisayarı yeniden başlatın. Yine olmazsa yöneticinize haber verin.";

    public const string NotStarted = "Otomasyon başlatılamadı";

    public const string NotStartedText = "Beklenmeyen bir hata oldu. Yeniden deneyin; olmazsa bilgisayarı yeniden başlatın. Yine olmazsa yöneticinize haber verin.";

    public const string OpenAlready = "Otomasyon zaten açık";

    public const string OpenWithoutAnswer =
        "Açık olan Otomasyon yanıt vermiyor. Birkaç saniye bekleyip yeniden deneyin; olmazsa bilgisayarı yeniden başlatın.";

    public const string OpenAsAdministrator =
        "Açık olan Otomasyon yönetici olarak çalıştırılmış, bu yüzden buradan öne getirilemiyor. Görev çubuğundan o pencereye geçin ya da onu kapatıp yeniden deneyin.";

    // At work, and the end.
    public const string SomethingWentWrong = "Beklenmeyen bir hata oldu; son işleminizi kontrol edin. Ayrıntısı günlükte.";

    public const string LeaveQuestion = "Otomasyon kapatılsın mı?";

    public const string OthersAreLost = "Bu kişilerin açık sekmeleri var. Sekmeler kapanır, kaydedilmemiş bilgiler kaybolur.";

    public const string Closing = "Kapatılıyor…";

    public const string ClosingText = "Oturumlar kapatılıyor; birkaç saniye sürer.";

    public static string ServerOf(string? address) => $"{Server}: {address}";

    public static string NotPackagedServer(string packaged, string? address) =>
        $"Bu program {packaged} için hazırlandı, ama şimdi {address} adresine bağlı. Sunucunun değiştiğini size kimse söylemediyse giriş yapmayın, yöneticinize sorun.";

    public static string Version(string version) => $"Sürüm {version}";

    public static string Folder(string text, string folder) => $"{text}{Environment.NewLine}{Environment.NewLine}{folder}";

    /// <summary>So that one sees that a try that failed again was made.</summary>
    public static string LastTry(DateTime time) => $"Son deneme: {time:HH:mm:ss}";

    /// <summary>What somebody has open. One tab is "Ana Sayfa", which is always there: then only that the workspace is open.</summary>
    public static string Open(int tabs) => tabs > 1 ? $"{tabs} sekmesi açık" : WorkspaceOpen;

    /// <summary>For a screen reader: whose row it is, and what the button in it does.</summary>
    public static string Of(string name, string what) => $"{name}: {what}";
}
