using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.IntegrationTests;

/// <summary>The word for where a transfer stands (T2-06), on the screen and under "Durum" in its Excel files.</summary>
public sealed class TransferStatusTextsTests
{
    [Theory]
    [InlineData(TransferStatus.Preparing, "Hazırlanıyor")]
    [InlineData(TransferStatus.OnTheWay, "Yolda")]
    [InlineData(TransferStatus.Received, "Teslim alındı")]
    [InlineData(TransferStatus.Cancelled, "İptal edildi")]
    public void The_screen_and_the_files_say_the_same(TransferStatus status, string expected) =>
        Assert.Equal((expected, expected), (TransferTexts.StatusName(status), TransferExportSource.StatusText(status)));

    /// <summary>Of a value it does not know the screen says cancelled, and the file writes the number.</summary>
    [Fact]
    public void An_unknown_value_is_written_differently() =>
        Assert.Equal(("İptal edildi", "99"), (TransferTexts.StatusName((TransferStatus)99), TransferExportSource.StatusText((TransferStatus)99)));
}
