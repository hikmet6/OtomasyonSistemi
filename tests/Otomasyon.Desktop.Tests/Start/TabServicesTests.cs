using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Tests.Core;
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
}
