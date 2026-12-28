using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The live signals of the transfers (T2-06): every write names the transfer and both of its ends; a refused one tells nobody.</summary>
public sealed class LiveTransferSignalTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    [Fact]
    public async Task Opening_and_cancelling_tell_both_locations_and_a_refused_write_nobody()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = await route.Source.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 1))).Header.Id;
        var opened = await listener.WaitForAsync(s => s.Topic == LiveTopic.Transfers);
        using (var refused = await admin.Http.CancelTransferAsync(id, null))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Transfers && s != opened);
        using (await admin.Http.CancelTransferAsync(id, "Vazgeçildi"))
        {
        }

        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
        var signals = listener.Received.Where(s => s.Topic == LiveTopic.Transfers).ToList();
        Assert.Equal(2, signals.Count);
        Assert.All(signals, s =>
        {
            Assert.Equal((id, false), (s.DocumentId!.Value, s.Wide));
            Assert.Equal([product.Id], s.ProductIds);
            Assert.Equal(new[] { route.Source.Branch.Id, route.Target.Branch.Id }.Order(), s.BranchIds.Order());
        });
    }
}
