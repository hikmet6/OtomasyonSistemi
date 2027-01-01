using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Http;

/// <summary>A live connection that can be told that its page or its computer was away for a while.</summary>
public interface ILiveConnection : ILiveTransport
{
    /// <summary>Down, it tries at once instead of waiting for its next try; up after a long time away, it may be dead without knowing it and is made anew.</summary>
    Task BackInForegroundAsync(TimeSpan hidden);
}
