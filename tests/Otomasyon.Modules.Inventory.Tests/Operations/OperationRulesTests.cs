using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Tests.Operations;

/// <summary>Which fields every stock operation requires or refuses, before anything is read (issue 11, "Uç tablosu").</summary>
public sealed class OperationRulesTests
{
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Bin = Guid.NewGuid();
    private static readonly Guid OtherBin = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Reason = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly Guid OtherCondition = Guid.NewGuid();

    /// <summary>A request each operation accepts as it is.</summary>
    private static StockOperationRequest Valid(StockOperation operation) => operation switch
    {
        StockOperation.Entry => new("k", [new(Product, 1, ToBinId: Bin, LotNo: "L1", ReceiptDate: new DateOnly(2026, 12, 1), UnitPrice: 10)], SupplierId: Party),
        StockOperation.Adjustment => new("k", [new(Product, 1, ToBinId: Bin)], ReasonId: Reason),
        StockOperation.Sale => new("k", [new(Product, 1, UnitPrice: 125, Currency: "USD", Rate: 34)], Branch, PartyId: Party),
        StockOperation.Waste => new("k", [new(Product, 1, FromBinId: Bin)], ReasonId: Reason),
        StockOperation.InternalUse => new("k", [new(Product, 1, UnitPrice: 5)], Branch, Note: "atölye"),
        StockOperation.Move => new("k", [new(Product, 1, FromBinId: Bin, ToBinId: OtherBin)]),
        StockOperation.Correction => new("k", [new(Product, 1, FromBinId: Bin, ToBinId: OtherBin)], ReasonId: Reason),
        StockOperation.ConditionChange => new("k", [new(Product, 1, FromBinId: Bin, FromConditionId: Condition, ToConditionId: OtherCondition)]),
        StockOperation.MarkDamaged => new("k", [new(Product, 1, FromBinId: Bin)]),
        StockOperation.Restore => new("k", [new(Product, 1, ToBinId: OtherBin, ToConditionId: Condition)], Branch),
        StockOperation.Reserve => new("k", [new(Product, 1)], Branch, PartyId: Party),
        StockOperation.Deliver => new("k", [new(Product, 1, UnitPrice: 130, Currency: "EUR")], Branch, PartyId: Party, Note: "teslim"),
        StockOperation.Unreserve => new("k", [new(Product, 1, ToBinId: Bin)], Branch),
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    public static TheoryData<StockOperation> Operations() => [.. Enum.GetValues<StockOperation>()];

    [Theory]
    [MemberData(nameof(Operations))]
    public void Every_operation_takes_its_valid_form(StockOperation operation)
    {
        Assert.Null(OperationRules.Check(OperationRules.For(operation), Valid(operation)));
    }

    [Fact]
    public void Every_operation_has_one_row_with_its_kind_and_permission()
    {
        Assert.Equal(Enum.GetValues<StockOperation>(), OperationRules.All.Select(s => s.Operation));
        Assert.Equal(
            [
                (MovementKind.Receipt, InventoryPermissions.StockEntryCreate),
                (MovementKind.CountAdjustment, InventoryPermissions.StockEntryAdjust),
                (MovementKind.Sale, InventoryPermissions.StockExitSell),
                (MovementKind.Waste, InventoryPermissions.StockExitWaste),
                (MovementKind.InternalUse, InventoryPermissions.StockExitInternalUse),
                (MovementKind.Move, InventoryPermissions.StockMoveMove),
                (MovementKind.Correction, InventoryPermissions.StockMoveCorrect),
                (MovementKind.ConditionChange, InventoryPermissions.StockConditionChange),
                (MovementKind.MarkDamaged, InventoryPermissions.DamagedMark),
                (MovementKind.RestoreFromDamaged, InventoryPermissions.DamagedRestore),
                (MovementKind.Reserve, InventoryPermissions.ReservationsCreate),
                (MovementKind.Deliver, InventoryPermissions.ReservationsDeliver),
                (MovementKind.Unreserve, InventoryPermissions.ReservationsCancel),
            ],
            OperationRules.All.Select(s => (s.Kind, s.Permission)));
    }

    [Theory]
    [InlineData(StockOperation.Sale, "Müşteri seçin.")]
    [InlineData(StockOperation.Reserve, "Müşteri seçin.")]
    public void A_sale_and_a_reservation_need_a_customer(StockOperation operation, string message)
    {
        Assert.Equal(("partyId", message), OperationRules.Check(OperationRules.For(operation), Valid(operation) with { PartyId = null }));
    }

    [Theory]
    [InlineData(StockOperation.Entry)]
    [InlineData(StockOperation.Adjustment)]
    [InlineData(StockOperation.Waste)]
    [InlineData(StockOperation.InternalUse)]
    [InlineData(StockOperation.Move)]
    [InlineData(StockOperation.Correction)]
    [InlineData(StockOperation.ConditionChange)]
    [InlineData(StockOperation.MarkDamaged)]
    [InlineData(StockOperation.Restore)]
    public void Only_a_sale_and_a_reservation_take_a_customer(StockOperation operation)
    {
        Assert.Equal("partyId", OperationRules.Check(OperationRules.For(operation), Valid(operation) with { PartyId = Party })?.Field);
    }

    [Fact]
    public void A_purchase_needs_its_supplier_and_nothing_else_takes_one()
    {
        Assert.Equal(("supplierId", "Tedarikçiyi seçin."), OperationRules.Check(OperationRules.For(StockOperation.Entry), Valid(StockOperation.Entry) with { SupplierId = null }));
        foreach (var operation in Enum.GetValues<StockOperation>().Where(o => o != StockOperation.Entry))
        {
            Assert.Equal("supplierId", OperationRules.Check(OperationRules.For(operation), Valid(operation) with { SupplierId = Party })?.Field);
        }
    }

    [Theory]
    [InlineData(StockOperation.Adjustment, StockReasonScope.Adjustment)]
    [InlineData(StockOperation.Waste, StockReasonScope.Waste)]
    [InlineData(StockOperation.Correction, StockReasonScope.Correction)]
    public void Some_operations_need_a_reason_of_their_scope(StockOperation operation, StockReasonScope scope)
    {
        var spec = OperationRules.For(operation);

        Assert.Equal((FieldRule.Required, scope), (spec.Reason, spec.ReasonScope));
        Assert.Equal(("reasonId", "Gerekçe seçin."), OperationRules.Check(spec, Valid(operation) with { ReasonId = null }));
    }

    [Fact]
    public void Marking_damaged_takes_a_reason_if_given_and_the_others_take_none()
    {
        var damaged = OperationRules.For(StockOperation.MarkDamaged);
        Assert.Equal((FieldRule.Optional, StockReasonScope.Damage), (damaged.Reason, damaged.ReasonScope));
        Assert.Null(OperationRules.Check(damaged, Valid(StockOperation.MarkDamaged) with { ReasonId = Reason }));
        foreach (var operation in new[] { StockOperation.Entry, StockOperation.Sale, StockOperation.InternalUse, StockOperation.Move, StockOperation.ConditionChange, StockOperation.Restore, StockOperation.Reserve })
        {
            Assert.Equal("reasonId", OperationRules.Check(OperationRules.For(operation), Valid(operation) with { ReasonId = Reason })?.Field);
        }
    }

    [Theory]
    [InlineData(StockOperation.Adjustment)]
    [InlineData(StockOperation.Waste)]
    [InlineData(StockOperation.Move)]
    [InlineData(StockOperation.Correction)]
    [InlineData(StockOperation.ConditionChange)]
    [InlineData(StockOperation.MarkDamaged)]
    [InlineData(StockOperation.Restore)]
    [InlineData(StockOperation.Reserve)]
    public void A_price_belongs_only_to_a_purchase_a_sale_and_internal_use(StockOperation operation)
    {
        var request = Valid(operation);
        var priced = request with { Lines = [request.Lines[0] with { UnitPrice = 10 }] };

        Assert.Equal("lines[0].unitPrice", OperationRules.Check(OperationRules.For(operation), priced)?.Field);
    }

    [Theory]
    [InlineData(StockOperation.Entry)]
    [InlineData(StockOperation.Sale)]
    [InlineData(StockOperation.InternalUse)]
    public void A_purchase_a_sale_and_internal_use_take_a_price_or_none(StockOperation operation)
    {
        var request = Valid(operation);
        Assert.Equal(FieldRule.Optional, OperationRules.For(operation).Price);
        Assert.Null(OperationRules.Check(OperationRules.For(operation), request with { Lines = [request.Lines[0] with { UnitPrice = null, Currency = null, Rate = null }] }));
    }

    [Theory]
    [InlineData(StockOperation.Entry, "lines[0].toBinId")]
    [InlineData(StockOperation.Adjustment, "lines[0].toBinId")]
    [InlineData(StockOperation.Move, "lines[0].toBinId")]
    [InlineData(StockOperation.Correction, "lines[0].toBinId")]
    [InlineData(StockOperation.Restore, "lines[0].toBinId")]
    public void A_target_shelf_is_needed_where_the_goods_go_onto_a_shelf(StockOperation operation, string field)
    {
        var request = Valid(operation);

        Assert.Equal(field, OperationRules.Check(OperationRules.For(operation), request with { Lines = [request.Lines[0] with { ToBinId = null }] })?.Field);
    }

    [Theory]
    [InlineData(StockOperation.Sale)]
    [InlineData(StockOperation.Waste)]
    [InlineData(StockOperation.InternalUse)]
    [InlineData(StockOperation.MarkDamaged)]
    [InlineData(StockOperation.Reserve)]
    public void An_exit_or_an_area_operation_takes_no_target_shelf(StockOperation operation)
    {
        var request = Valid(operation);

        Assert.Equal("lines[0].toBinId", OperationRules.Check(OperationRules.For(operation), request with { Lines = [request.Lines[0] with { ToBinId = OtherBin }] })?.Field);
    }

    [Theory]
    [InlineData(StockOperation.Entry)]
    [InlineData(StockOperation.Adjustment)]
    public void An_entry_takes_no_source(StockOperation operation)
    {
        var request = Valid(operation);

        Assert.Equal("lines[0].fromBinId", OperationRules.Check(OperationRules.For(operation), request with { Lines = [request.Lines[0] with { FromBinId = Bin }] })?.Field);
    }

    [Theory]
    [InlineData(StockOperation.Sale)]
    [InlineData(StockOperation.Waste)]
    [InlineData(StockOperation.InternalUse)]
    [InlineData(StockOperation.Move)]
    [InlineData(StockOperation.MarkDamaged)]
    [InlineData(StockOperation.Restore)]
    [InlineData(StockOperation.Reserve)]
    public void A_picked_source_needs_the_location_when_no_shelf_is_named(StockOperation operation)
    {
        var request = Valid(operation);
        var picked = request with { BranchId = null, Lines = [request.Lines[0] with { FromBinId = null }] };

        Assert.Equal(("branchId", "Lokasyonu seçin."), OperationRules.Check(OperationRules.For(operation), picked));
        Assert.Null(OperationRules.Check(OperationRules.For(operation), picked with { BranchId = Branch }));
    }

    [Theory]
    [InlineData(StockOperation.Correction)]
    [InlineData(StockOperation.ConditionChange)]
    public void A_correction_and_a_condition_change_name_their_source_shelf(StockOperation operation)
    {
        var request = Valid(operation);

        Assert.Equal(
            ("lines[0].fromBinId", "Kaynak rafı seçin."),
            OperationRules.Check(OperationRules.For(operation), request with { BranchId = Branch, Lines = [request.Lines[0] with { FromBinId = null }] }));
    }

    [Fact]
    public void A_condition_change_stays_on_its_shelf_and_needs_two_different_conditions()
    {
        var spec = OperationRules.For(StockOperation.ConditionChange);
        var line = Valid(StockOperation.ConditionChange).Lines[0];
        StockOperationRequest With(OperationLine changed) => new("k", [changed]);

        Assert.Null(OperationRules.Check(spec, With(line with { ToBinId = Bin })));
        Assert.Equal("lines[0].toBinId", OperationRules.Check(spec, With(line with { ToBinId = OtherBin }))?.Field);
        Assert.Equal("lines[0].fromConditionId", OperationRules.Check(spec, With(line with { FromConditionId = null }))?.Field);
        Assert.Equal("lines[0].toConditionId", OperationRules.Check(spec, With(line with { ToConditionId = null }))?.Field);
        Assert.Equal(
            ("lines[0].toConditionId", "Yeni durum mevcut durumdan farklı olmalı."),
            OperationRules.Check(spec, With(line with { ToConditionId = Condition })));
    }

    [Theory]
    [InlineData(StockOperation.Sale)]
    [InlineData(StockOperation.Move)]
    [InlineData(StockOperation.Correction)]
    [InlineData(StockOperation.MarkDamaged)]
    [InlineData(StockOperation.Reserve)]
    public void Only_entries_a_condition_change_and_a_return_from_Hasarli_choose_the_target_condition(StockOperation operation)
    {
        var request = Valid(operation);

        Assert.Equal("lines[0].toConditionId", OperationRules.Check(OperationRules.For(operation), request with { Lines = [request.Lines[0] with { ToConditionId = Condition }] })?.Field);
    }

    [Theory]
    [InlineData(StockOperation.Sale)]
    [InlineData(StockOperation.Move)]
    [InlineData(StockOperation.Reserve)]
    public void A_lot_and_a_receipt_date_belong_only_to_entries(StockOperation operation)
    {
        var request = Valid(operation);
        var spec = OperationRules.For(operation);

        Assert.Equal("lines[0].lotNo", OperationRules.Check(spec, request with { Lines = [request.Lines[0] with { LotNo = "L1" }] })?.Field);
        Assert.Equal("lines[0].receiptDate", OperationRules.Check(spec, request with { Lines = [request.Lines[0] with { ReceiptDate = new DateOnly(2026, 1, 1) }] })?.Field);
    }

    [Fact]
    public void A_form_needs_a_line_and_every_line_a_product()
    {
        var spec = OperationRules.For(StockOperation.Sale);
        var request = Valid(StockOperation.Sale);

        Assert.Equal("lines", OperationRules.Check(spec, request with { Lines = [] })?.Field);
        Assert.Equal("lines", OperationRules.Check(spec, request with { Lines = null! })?.Field);
        Assert.Equal("lines[1].productId", OperationRules.Check(spec, request with { Lines = [request.Lines[0], request.Lines[0] with { ProductId = Guid.Empty }] })?.Field);
    }

    [Fact]
    public void A_delivery_and_a_return_take_from_the_reservation_itself_and_only_a_delivery_takes_a_price()
    {
        var deliver = OperationRules.For(StockOperation.Deliver);
        var unreserve = OperationRules.For(StockOperation.Unreserve);
        var delivery = Valid(StockOperation.Deliver);
        var back = Valid(StockOperation.Unreserve);

        // T2-04, K17: an order is delivered from a shelf too; a return only ever empties the document's areas.
        Assert.Null(OperationRules.Check(deliver, delivery with { Lines = [delivery.Lines[0] with { FromBinId = Bin }] }));
        Assert.Equal("lines[0].fromBinId", OperationRules.Check(unreserve, back with { Lines = [back.Lines[0] with { FromBinId = Bin }] })?.Field);
        Assert.Equal("branchId", OperationRules.Check(deliver, delivery with { BranchId = null })?.Field);
        Assert.Equal("partyId", OperationRules.Check(deliver, delivery with { PartyId = null })?.Field);
        Assert.Equal("lines[0].toBinId", OperationRules.Check(unreserve, back with { Lines = [back.Lines[0] with { ToBinId = null }] })?.Field);
        Assert.Equal("lines[0].unitPrice", OperationRules.Check(unreserve, back with { Lines = [back.Lines[0] with { UnitPrice = 1 }] })?.Field);
        Assert.Equal("partyId", OperationRules.Check(unreserve, back with { PartyId = Party })?.Field);

        // T2-09, S21: goods may come back in another condition than they were picked in; a delivery names none.
        Assert.Null(OperationRules.Check(unreserve, back with { Lines = [back.Lines[0] with { FromBatchId = Bin, FromConditionId = Bin, ToConditionId = Party }] }));
        Assert.Equal("lines[0].toConditionId", OperationRules.Check(deliver, delivery with { Lines = [delivery.Lines[0] with { ToConditionId = Party }] })?.Field);
    }
}
