namespace Otomasyon.Desktop.Core;

/// <summary>What the core of the desktop app tells people. The refusals of a sign-in are the web's (<see cref="Web.Ui.Auth.LoginTexts"/>).</summary>
public static class DesktopTexts
{
    /// <summary>The tab of the home view, and every other tab while it shows that view.</summary>
    public const string Home = "Ana Sayfa";

    /// <summary>What waits for somebody: the button of the rail, and its tab.</summary>
    public const string Tasks = "Görevler";

    /// <summary>A tab at a page that is no screen of the menu and has not told its title yet.</summary>
    public const string SomePage = "Sayfa";

    public const string TooManyTabs = "En çok 12 sekme açılabilir. Birini kapatıp yeniden deneyin.";

    public const string AddressMissing = "Sunucu adresini yazın.";

    public const string NoAddress = "Bu bir sunucu adresi değil. Örnek: sunucu.ornek.com";

    public const string OtherScheme = "Sunucu adresi https:// ile başlar.";

    public const string HttpElsewhere = "http:// yalnız bu bilgisayardaki bir sunucu içindir. Adresi https:// ile yazın.";

    public const string MoreThanAddress = "Yalnız sunucunun adresini yazın; sayfa adresi ve kullanıcı adı olmadan. Örnek: sunucu.ornek.com";

    public const string ServerNotReached = "Sunucuya ulaşılamadı. Bağlantınızı ve sunucu adresini kontrol edip yeniden deneyin.";

    public const string CertificateNotTrusted =
        "Bu adresin güvenlik sertifikasına güvenilmiyor. Adresi ve bilgisayarın tarihini kontrol edin; ikisi de doğruysa yöneticinize haber verin.";

    public const string OtherServer = "Bu adreste Otomasyon sunucusu yok, başka bir şey cevap veriyor. Adresi kontrol edip yeniden deneyin.";

    public const string NoAnswer = "Sunucu cevap vermedi. Biraz sonra yeniden deneyin.";

    public const string NoRoom = "Bu bilgisayarda en çok 3 kişi açık kalabilir. Önce birinin çalışma alanını kapatın.";

    public const string Busy = "Önceki giriş denemesi sürüyor. Cevabını bekleyin.";

    public const string ComputerNotRead = "Bu bilgisayarın kaydı şu anda okunamıyor. Biraz sonra yeniden deneyin; olmazsa bilgisayarı yeniden başlatın.";

    /// <summary>Beside the outcome of a sign-in, whatever it is.</summary>
    public const string ComputerNotKept = "Bu bilgisayarın kaydı diske yazılamadı. Bir sonraki girişte yeniden yönetici onayı gerekebilir.";
}
