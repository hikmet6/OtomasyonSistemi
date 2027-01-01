using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Start;

/// <summary>What the program brings for the tabs of a workspace (<see cref="DesktopHost.AddTabServices"/>).</summary>
internal static class TabServices
{
    public static void Add(IServiceCollection services) => services
        .AddTabViews()
        .AddSingleton<StatusLine>()
        .AddSingleton<IBarcodeScanner, NoCamera>()
        .AddSingleton<IFileDownloader, NoDownloads>();
}
