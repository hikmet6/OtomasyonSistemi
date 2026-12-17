using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Tara's camera messages (issue 16b, K8 and K9): an address without HTTPS, a refused permission, no camera, a camera in use
/// by another app, and anything else. Pure; the camera itself is tried in the browser and on the owner's iPhone.
/// </summary>
public sealed class ScanTextsTests
{
    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, false, true)]
    [InlineData("NotAllowedError", false, true)]
    public void Without_a_secure_address_it_asks_for_https(string? error, bool secure, bool media)
    {
        Assert.Equal("Kamera yalnızca HTTPS adreste çalışır; adresi https:// ile açın.", ScanTexts.ForCameraError(error, secure, media));
    }

    [Theory]
    [InlineData("NotAllowedError", "Kamera izni verilmedi; tarayıcı ayarlarından izin verin.")]
    [InlineData("SecurityError", "Kamera izni verilmedi; tarayıcı ayarlarından izin verin.")]
    [InlineData("NotFoundError", "Bu cihazda kamera bulunamadı.")]
    [InlineData("OverconstrainedError", "Bu cihazda kamera bulunamadı.")]
    [InlineData("NotReadableError", "Kamera başka bir uygulama tarafından kullanılıyor.")]
    [InlineData("AbortError", ScanTexts.CameraFailed)]
    [InlineData("TypeError", ScanTexts.CameraFailed)]
    [InlineData("", ScanTexts.CameraFailed)]
    public void Each_camera_error_has_its_message(string error, string message)
    {
        Assert.Equal(message, ScanTexts.ForCameraError(error, isSecureContext: true, hasMediaDevices: true));
    }

    [Theory]
    [InlineData("NotReadableError", true)]
    [InlineData("AbortError", true)]
    [InlineData("NotAllowedError", false)]
    [InlineData("NotFoundError", false)]
    [InlineData(null, false)]
    public void The_camera_is_offered_again_only_when_trying_again_may_help(string? error, bool offered)
    {
        Assert.Equal(offered, ScanTexts.CanReopen(ScanTexts.ForCameraError(error, isSecureContext: true, hasMediaDevices: true)));
        Assert.False(ScanTexts.CanReopen(ScanTexts.ForCameraError(error, isSecureContext: false, hasMediaDevices: true)));
    }

    [Fact]
    public void A_secure_browser_without_a_camera_interface_has_no_camera()
    {
        Assert.Equal("Bu cihazda kamera bulunamadı.", ScanTexts.ForCameraError(null, isSecureContext: true, hasMediaDevices: false));
    }

    [Fact]
    public void A_working_camera_has_no_message()
    {
        Assert.Null(ScanTexts.ForCameraError(null, isSecureContext: true, hasMediaDevices: true));
    }

    [Fact]
    public void The_fallbacks_are_named_in_the_general_message()
    {
        Assert.Contains("Elle yaz", ScanTexts.CameraFailed, StringComparison.Ordinal);
        Assert.Contains("Fotoğraftan oku", ScanTexts.CameraFailed, StringComparison.Ordinal);
    }
}
