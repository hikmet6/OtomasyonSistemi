using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Tests.Start;

/// <summary>What the program brings for the screens in the tabs, which they have from the browser on the web.</summary>
public sealed class TabServicesTests
{
    [Fact]
    public Task Everything_the_core_leaves_to_the_program_is_there() => ProgramStage.RunAsync(async stage =>
    {
        await using var tab = (await stage.SignInAsync("ayse")).TabServices.CreateAsyncScope();

        Assert.All(FakeWindow.Services, type => Assert.NotNull(tab.ServiceProvider.GetService(type)));
    });

    [Fact]
    public Task The_scan_window_says_that_there_is_no_camera() => ProgramStage.RunAsync(async stage =>
    {
        await using var tab = (await stage.SignInAsync("ayse")).TabServices.CreateAsyncScope();
        var scanner = tab.ServiceProvider.GetRequiredService<IBarcodeScanner>();

        var support = await scanner.ProbeAsync();
        var error = await scanner.StartAsync(default, _ => Task.CompletedTask, () => Task.CompletedTask);

        Assert.Equal(ScanTexts.NoCamera, ScanTexts.ForCameraError(null, support.IsSecureContext, support.HasMediaDevices));
        Assert.Equal(ScanTexts.NoCamera, ScanTexts.ForCameraError(error, isSecureContext: true, hasMediaDevices: true));
        Assert.Null(await scanner.DecodeImageAsync(default));
        await scanner.StopAsync();
    });

    /// <summary>Until slice 07 writes the files. The server is not asked for one that nobody gets.</summary>
    [Fact]
    public Task That_there_are_no_files_yet_is_said_in_the_status_line_of_whoever_wanted_one() => ProgramStage.RunAsync(async stage =>
    {
        var (ayse, mehmet) = (await stage.SignInAsync("ayse"), await stage.SignInAsync("mehmet"));
        var (hers, his) = (View(stage, ayse), View(stage, mehmet));
        await using var tab = mehmet.TabServices.CreateAsyncScope();
        var files = tab.ServiceProvider.GetRequiredService<IFileDownloader>();

        await files.OpenAsync("application/pdf", () => throw new InvalidOperationException("Nobody asks for the file."));
        Assert.Contains(ProgramTexts.NoDownloads, his.Texts);
        await files.DownloadAsync("liste.xlsx", [1], ExcelFile.ContentType);

        Assert.Contains(ProgramTexts.NoDownloads, his.Texts);
        Assert.DoesNotContain(ProgramTexts.NoDownloads, hers.Texts);
    });

    private static Seen View(ProgramStage stage, Workspace workspace) =>
        new(new WorkspaceView(stage.Core, workspace, new WebEnvironment(stage.Folder.Of("WebView2"), NullLogger<WebEnvironment>.Instance), "1.2.3"));
}
