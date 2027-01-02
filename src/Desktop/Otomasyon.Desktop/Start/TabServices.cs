using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Windows;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Start;

/// <summary>What the program brings for the tabs of a workspace (<see cref="DesktopHost.AddTabServices"/>).</summary>
internal static class TabServices
{
    public static void Add(IServiceCollection services, Questions questions, Func<SaveRequest, string?> askPlace) => services
        .AddTabViews()
        .AddSingleton<StatusLine>()
        .AddSingleton<IBarcodeScanner, NoCamera>()
        .AddSingleton(questions)
        .AddSingleton(askPlace)
        .AddSingleton<IFileDownloader, FileHandover>();
}
