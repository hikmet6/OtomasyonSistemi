namespace Otomasyon.Web.Ui.Scanning;

/// <summary>Tara's texts (issue 16b, K8 and K9).</summary>
public static class ScanTexts
{
    public const string Title = "Tara";

    public const string Hint = "Barkodu ya da raf etiketini kameraya gösterin.";

    public const string Manual = "Elle yaz";

    public const string Photo = "Fotoğraftan oku";

    public const string InvalidCode = "Okunan kod geçersiz.";

    public const string NoPermission = "Bu işlem için yetkiniz yok.";

    public const string NothingInPhoto = "Fotoğrafta okunabilen bir kod bulunamadı.";

    public const string Insecure = "Kamera yalnızca HTTPS adreste çalışır; adresi https:// ile açın.";

    public const string Refused = "Kamera izni verilmedi; tarayıcı ayarlarından izin verin.";

    public const string NoCamera = "Bu cihazda kamera bulunamadı.";

    public const string InUse = "Kamera başka bir uygulama tarafından kullanılıyor.";

    public const string CameraFailed = "Kamera açılamadı; Elle yaz ya da Fotoğraftan oku ile devam edin.";

    public const string Reopen = "Kamerayı yeniden aç";

    /// <summary>
    /// Whether "Kamerayı yeniden aç" is offered for the camera's message: when trying again may help (the camera was in
    /// use, failed or went away), not when the address, the permission or the device rules it out.
    /// </summary>
    public static bool CanReopen(string? cameraMessage) => cameraMessage is InUse or CameraFailed;

    /// <summary>The dialog's message when the catalog knows nothing by the code.</summary>
    public static string NotFound(string read) => $"Kayıtlı ürün ya da raf bulunamadı: {read}";

    /// <summary>
    /// The message for a camera that did not open (null when it did): the browser's error name (<c>DOMException.name</c>),
    /// whether the address is secure (HTTPS or localhost) and whether the browser offers <c>getUserMedia</c>.
    /// </summary>
    public static string? ForCameraError(string? errorName, bool isSecureContext, bool hasMediaDevices)
    {
        if (!isSecureContext)
        {
            return Insecure;
        }

        if (!hasMediaDevices)
        {
            return NoCamera;
        }

        return errorName switch
        {
            null => null,
            "NotAllowedError" or "SecurityError" => Refused,
            "NotFoundError" or "OverconstrainedError" => NoCamera,
            "NotReadableError" => InUse,
            _ => CameraFailed,
        };
    }
}
