using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Pages.Transfers;

/// <summary>
/// What the windows that take goods off the way share (T2-06): Teslim al, Gönderende kalmış and Kayıp list what is on the way
/// by product and condition, with empty boxes, so that somebody counts; one button fills the empty ones. A part may be named:
/// the rest stays on the way.
/// </summary>
/// <typeparam name="TRequest">The step's request.</typeparam>
public abstract class OnTheWayDialog<TRequest> : TransferStepDialog<TRequest>
    where TRequest : class
{
    protected List<Row> Rows { get; private set; } = [];

    /// <summary>The rows the last send carried, in the order the API counts its line errors.</summary>
    protected List<Row> Sent { get; private set; } = [];

    protected bool AnyTyped => Rows.Any(r => r.Quantity > 0);

    protected override void OnInitialized()
    {
        base.OnInitialized();
        Rows = [.. Transfer.Goods.Where(g => g.OnTheWay > 0).Select(g => new Row(g))];
    }

    protected void FillWithTheRest() => Rows.ForEach(r => r.Quantity ??= OperationTexts.Plain(r.Goods.OnTheWay));

    /// <summary>The rows with a quantity, which is what goes.</summary>
    protected List<Row> TakeTyped() => Sent = [.. Rows.Where(r => r.Quantity > 0)];

    protected string? LineError(Row row, string field) => Failure is null ? null : OperationTexts.LineError(Failure, Sent.IndexOf(row), field);

    protected int RowOf(int line) => line < Sent.Count ? Rows.IndexOf(Sent[line]) : line;

    /// <summary>What is left may have changed: the rows show it with what was typed; goods that are off the way by now go unless something is typed for them.</summary>
    protected override void Follow(TransferDetail now)
    {
        base.Follow(now);
        foreach (var goods in now.Goods)
        {
            if (Rows.FirstOrDefault(r => (r.Goods.ProductId, r.Goods.ConditionId) == (goods.ProductId, goods.ConditionId)) is { } row)
            {
                row.Goods = goods;
            }
        }

        Rows.RemoveAll(r => r.Goods.OnTheWay <= 0 && r.Quantity is null);
    }

    protected sealed class Row(TransferGoods goods)
    {
        public TransferGoods Goods { get; set; } = goods;

        public decimal? Quantity { get; set; }

        /// <summary>Where goods that stayed at the sender lie; the other steps ask for no place.</summary>
        public BinInfo? ToBin { get; set; }

        public bool WantsBin => Quantity > 0 && ToBin is null;
    }
}
