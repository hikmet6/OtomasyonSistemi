namespace Otomasyon.Web.Ui.Live;

/// <summary>Where the live connection stands (issue 17, K9).</summary>
public enum LiveConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
}
