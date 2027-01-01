namespace Otomasyon.Modules.Identity.Devices;

/// <summary>The registered device the request comes from: a browser says it with its device cookie.</summary>
internal sealed class RequestDevice(DeviceCookie cookie)
{
    /// <summary>The device's id, or null when the request names none or not genuinely; whether it may be used is another question.</summary>
    public Guid? Id => cookie.DeviceId;

    /// <summary>Hands the device what names it from now on; the rest of this request already counts as coming from it.</summary>
    public void Assign(Guid deviceId) => cookie.Issue(deviceId);
}
