namespace Otomasyon.IntegrationTests;

/// <summary>
/// Why a window that is longer than the screen refused to save stands beside its buttons, the part that does not scroll: below its
/// boxes nobody sees it, and the button seems dead (SOLID-11 browser).
/// </summary>
public sealed class DialogRefusalTests
{
    /// <summary>The windows whose content has no upper bound (rows, lists) or is longer than a small screen.</summary>
    [Theory]
    [InlineData("Operations/BatchCostDialog")]
    [InlineData("Pages/Bins/BinBatchDialog")]
    [InlineData("Pages/Catalog/BaseCodeFormDialog")]
    [InlineData("Pages/Catalog/CategoryFormDialog")]
    [InlineData("Pages/Catalog/ProductFormDialog")]
    [InlineData("Pages/Devices/ApproveDeviceDialog")]
    [InlineData("Pages/Equivalence/GroupMembersDialog")]
    [InlineData("Pages/Deliveries/SlipRatesDialog")]
    [InlineData("Pages/Movements/SalePriceDialog")]
    [InlineData("Pages/Orders/AddOrderLinesDialog")]
    [InlineData("Pages/Orders/DeliverOrderDialog")]
    [InlineData("Pages/Orders/FetchOrderDialog")]
    [InlineData("Pages/Orders/OrderPricesDialog")]
    [InlineData("Pages/Orders/OrderQuantitiesDialog")]
    [InlineData("Pages/Orders/ReturnOrderDialog")]
    [InlineData("Pages/Orders/TakeOverAndDeliverDialog")]
    [InlineData("Pages/Parties/PartyFormDialog")]
    [InlineData("Pages/Transfers/DispatchTransferDialog")]
    [InlineData("Pages/Transfers/KeepTransferDialog")]
    [InlineData("Pages/Transfers/LoseTransferDialog")]
    [InlineData("Pages/Transfers/ReceiveTransferDialog")]
    [InlineData("Pages/Transfers/ReturnTransferDialog")]
    [InlineData("Pages/Transfers/SendIncomingDialog")]
    [InlineData("Pages/Users/UserBranchAccessDialog")]
    [InlineData("Pages/Users/UserFormDialog")]
    [InlineData("Pages/Users/UserRolesDialog")]
    public void The_refusal_of_a_long_window_is_not_in_the_part_that_scrolls(string window)
    {
        var parts = File.ReadAllText(Path.Combine(RepoFiles.WebUi, $"{window}.razor")).Split("<DialogActions>");

        Assert.Contains("<DialogRefusal>", parts[1], StringComparison.Ordinal);
        Assert.All([">@error</MudAlert>", "OtherErrors(failure", "<OperationErrorBand", "<TransferStepNotice"],
            refusal => Assert.DoesNotContain(refusal, parts[0], StringComparison.Ordinal));
    }

    /// <summary>The refusal is drawn once, among the buttons of the one open window.</summary>
    internal static void AssertBesideTheButtons(string refusal, string html)
    {
        var parts = html.Split("mud-dialog-actions");
        Assert.Equal(2, parts.Length);
        Assert.DoesNotContain(refusal, parts[0], StringComparison.Ordinal);
        Assert.Contains(refusal, parts[1], StringComparison.Ordinal);
    }
}
