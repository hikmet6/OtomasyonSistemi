using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Orders;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A number box keeps the message the form gave it when the user leaves it (T2-03 polish round, P-1): the control validates
/// itself on every key and on blur and would drop it. The components are drawn for real, without a browser.
/// </summary>
public sealed class FieldMessageTests
{
    [Fact]
    public async Task An_emptied_quantity_of_an_order_keeps_its_message_after_leaving_the_box()
    {
        var line = new OrderLine(Guid.NewGuid(), "R-1", "6204 ZZ", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 8, Waiting = 8 };
        var order = new OrderDetail(
            new OrderListItem(Guid.NewGuid(), "MS-000001", CustomerOrderType.Order, DocumentKind.CustomerOrder, Guid.NewGuid(), "M", Guid.NewGuid(), "C", "Cari",
                DateTimeOffset.UnixEpoch, null, false, true, 1, null) { Version = [1] }, [line]);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(UserClaims.Permission, InventoryPermissions.ReservationsCreate), new(UserClaims.Permission, InventoryPermissions.ReservationsCancel)], "test"));
        await using var screen = ComponentRenderer.Create(services =>
        {
            services.AddSingleton(DispatchProxy.Create<IOrdersClient, NoCalls>());
            services.AddCascadingValue(_ => Task.FromResult(new AuthenticationState(user)));
        });
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<OrderQuantitiesDialog>("Miktarlar",
            new DialogParameters<OrderQuantitiesDialog> { { d => d.Order, order } }));

        await screen.SendAsync("onfocus", new FocusEventArgs());
        await screen.SendAsync("oninput", new ChangeEventArgs { Value = string.Empty });
        Assert.Contains(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));

        await screen.SendAsync("onblur", new FocusEventArgs());
        Assert.Contains(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));

        await screen.SendAsync("oninput", new ChangeEventArgs { Value = "5" });
        await screen.SendAsync("onblur", new FocusEventArgs());
        Assert.DoesNotContain(OrderQuantityRow.EmptyMessage, await screen.HtmlAsync(root));
    }

    [Fact]
    public async Task A_message_of_the_server_under_a_quantity_stays_after_leaving_the_box()
    {
        await using var screen = ComponentRenderer.Create();
        var root = await screen.ShowAsync<QuantityField>(new() { [nameof(QuantityField.Quantity)] = 3m, [nameof(QuantityField.Error)] = "Stok yetmiyor." });

        await screen.SendAsync("onfocus", new FocusEventArgs());
        await screen.SendAsync("onblur", new FocusEventArgs());

        Assert.Contains("Stok yetmiyor.", await screen.HtmlAsync(root));
    }

    public class NoCalls : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException(targetMethod?.Name);
    }
}
