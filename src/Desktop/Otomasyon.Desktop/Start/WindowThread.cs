using System.Windows.Threading;
using Otomasyon.Desktop.Core;

namespace Otomasyon.Desktop.Start;

/// <summary>The thread of the window, as the core knows it.</summary>
internal sealed class WindowThread(Dispatcher ui) : IUiThread
{
    public bool IsCurrent => ui.CheckAccess();

    public void Post(Action action) => ui.BeginInvoke(action);
}
