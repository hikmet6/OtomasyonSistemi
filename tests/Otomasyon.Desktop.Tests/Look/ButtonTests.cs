using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Tests.Look;

public sealed class ButtonTests
{
    /// <summary>Otherwise a screen reader would read the drawing aloud, path by path.</summary>
    [Theory]
    [InlineData("IconButton")]
    [InlineData("IconButtonOnNavy")]
    public async Task A_button_that_is_only_an_icon_is_named_by_its_tooltip(string style)
    {
        var (name, icon) = await LookThread.RunAsync(() =>
        {
            var button = new Button { Style = (Style)Themed.Theme[style], Content = MudBlazor.Icons.Material.Filled.Close, ToolTip = "Listeden kaldır" };
            Themed.Show(button);
            return (UIElementAutomationPeer.CreatePeerForElement(button).GetName(), Themed.Part<MaterialIcon>(button).Icon);
        });

        Assert.Equal("Listeden kaldır", name);
        Assert.Equal(MudBlazor.Icons.Material.Filled.Close, icon);
    }
}
