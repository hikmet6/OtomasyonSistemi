namespace Otomasyon.Web.Ui.Auth;

/// <summary>What the person who signs in is told, on the sign-in page and in the desktop app's own sign-in window.</summary>
public static class LoginTexts
{
    /// <summary>The heading over <see cref="Waiting"/>.</summary>
    public const string WaitingTitle = "Cihaz onay bekliyor";

    public const string Waiting =
        "Bu cihaz ilk kez kullanılıyor ve yönetici onayı bekliyor. Yöneticiniz Cihazlar ekranından onayladıktan sonra tekrar giriş yapın.";

    /// <summary>A further try of a device that nobody has approved yet.</summary>
    public const string StillWaiting = "Cihaz henüz onaylanmadı.";

    /// <summary>The sentence for an outcome; null for a sign-in that succeeded.</summary>
    public static string? ForOutcome(LoginOutcome outcome) => outcome switch
    {
        LoginOutcome.Succeeded => null,
        LoginOutcome.InvalidCredentials => "Kullanıcı adı veya şifre hatalı.",
        LoginOutcome.LockedOut => "Çok fazla hatalı deneme yapıldı. Bir süre sonra tekrar deneyin ya da yöneticinize başvurun.",
        LoginOutcome.TooManyAttempts => "Bu bağlantıdan çok fazla giriş denemesi yapıldı. Bir dakika sonra tekrar deneyin.",
        LoginOutcome.DevicePending => Waiting,
        LoginOutcome.DeviceRevoked => "Bu cihazın kaydı iptal edildi. Yöneticinize başvurun.",
        LoginOutcome.NotAllowedOnDevice => "Bu cihazdan giriş yetkiniz yok. Yöneticinize başvurun.",
        _ => "Giriş yapılamadı. Bağlantınızı kontrol edip tekrar deneyin.",
    };
}
