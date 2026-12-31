# 05 - Inventory directions and copies

Status: resolved

See `../spec.md` for the rules that must hold. Paths are relative to `src/Modules/Inventory/Otomasyon.Modules.Inventory/` unless they start with `src/`; `Contracts/` = `src/Modules/Inventory/Otomasyon.Modules.Inventory.Contracts/`. `IT` = `tests/Otomasyon.IntegrationTests`, `UT` = `tests/Otomasyon.Modules.Inventory.Tests`.

## A3: "this document is an order" is owned by the highest layer

- **Principle:** dependency direction, duplicated rule (ADR 0009, 0016).
- **Places:** definition `Operations/CustomerOrderService.cs:255` `IsOrder`; engine uses `Stock/StockPosting.Allocation.cs:62,117,144,419`, `Stock/StockPosting.Arrivals.cs:24`; also `Stock/StockReadEndpoints.cs:70`, `Operations/MovementReversalEndpoints.cs:96`; second definition `src/Modules/Reporting/Otomasyon.Modules.Reporting/Movements/MovementQueries.cs:389`; patterns `Picking/PickSources.cs:67,87,118`, `Contracts/MovementTexts.cs:96`; inside SQL expressions `Operations/CustomerOrderService.Outgoing.cs:105`, `Operations/CustomerOrderService.Read.cs:360,432,453,455`, `Orders/OrderGoods.cs:49,68`, `Orders/OrderStanding.cs:29`, `Picking/PickSources.cs:98,119`, `Purchasing/PurchaseStock.cs:149`, `Counts/CountService.Area.cs:66`, `PutBacks/HeldShelves.cs:58,188,196` (with Transfer), `PutBacks/PutBackService.cs:97`, Reporting `MovementQueries.cs:392`. `Orders/OrderTake.cs` takes four messages and `Orders/OrderPutBack.cs` one from `CustomerOrderService`; `Stock/StockPosting.Allocation.cs` takes four `TransferService.*Reason` texts and `TransferService.CloseEmptyAsync`.
- **Harm:** the stock engine needs the order service to compile, so splitting it (A10) touches the engine.
- **Change:** `DocumentKinds.IsOrder(DocumentKind)` next to `enum DocumentKind` in `Contracts/StockContracts.cs`, used at the in-memory calls and in Reporting; delete the two old ones. Move the five order messages to `Orders/OrderRules.cs` and the four transfer reasons to `Transfers/TransferRules.cs`, texts unchanged. Leave SQL expressions (EF cannot translate the call); say so in a comment.
- **Tests:** IT `ReservationConcurrencyTests`, `OrderReadTests`, `OrderTableTests`, `StockAllocationTests`, `MovementReversalEndpointTests`, `MovementHistoryTests`; UT `OrderRulesTests`.

## B3: TransferService holds static code other layers use

- **Principle:** SRP.
- **Places:** bound-transfer writes in `Transfers/TransferService.Bound.cs` (`AddBound`, `CancelPreparingAsync`, `ReleaseAsync`, `CutAsync`, `CloseEmptyAsync`, four reasons), called from `Operations/CustomerOrderService.Fetch.cs:124,188,191`, `CustomerOrderService.Change.cs:270`, `Stock/StockPosting.Allocation.cs:392-397`. Queries `Transfers/TransferService.Work.cs:73,101,112` (`Untouched`, `ToPick`, `Incoming`), called from `Notifications/NotificationReader.cs:172-174`. `CheckBranchesAsync` (`Transfers/TransferService.cs:285`) is why `Replenishment/ReplenishmentService.cs:19,40` injects the whole service. Repeats: `TransferService.cs:226-227` spells out `HoldsAsync` (`TransferService.Steps.cs:272`); `AddOpened` (`TransferService.cs:153`) and `AddBound` (`Bound.cs:28`) build nearly the same rows.
- **Harm:** the engine and the order service depend on a class with 14 dependencies; editing transfer screens can change the engine's transaction unnoticed.
- **Change (moves only):** `Transfers/BoundTransfers.cs` (internal static): the five methods, four reasons, `SetCancelledAsync`, `HoldsAsync`. `Transfers/TransferQueries.cs` (internal static): the three queries and their private static queries. `ReleaseUnsentAsync` stays; `CancelAsync` calls `HoldsAsync`. Leave `CheckBranchesAsync`. Settle with A3 where the four reasons live (A3 says `TransferRules.cs`): put them in one place.
- **Tests:** IT `OrderFetchTests`, `OrderFetchUnhappyTests`, `OrderFetchConcurrencyTests`, `OrderFetchAllocationTests`, `TransferWorkTests`, `NotificationReadTests`, `NotificationArrivalTests`.

## A6 (Inventory part): copies of shared helpers

- **Principle:** duplicated helper.
- **Istanbul zone:** `Stock/StockPosting.cs:52,181,183-194` copies `src/BuildingBlocks/Otomasyon.SharedKernel/IstanbulTime.cs` (also B9). `Today()` becomes `IstanbulTime.DayOf(clock.GetUtcNow())`; field and `FindIstanbul` go. **Midnight test first** (fake clock): the engine and the forms must agree on "today" between 00:00 and 03:00.
- **Quantity text** `ToString("0.###", tr-TR)`: shared `Contracts/MovementTexts.cs:171` `Number`. Copies: `Stock/StockPosting.cs:196`, `Operations/CustomerOrderService.Orders.cs:281`, `Operations/CustomerOrderService.Close.cs:319`, `Orders/OrderRules.cs:21`, `Picking/PickListService.cs:383`, `Distribution/DistributionDelivery.cs:49`, `Putaway/PutawayService.cs:321`, `Transfers/TransferService.Steps.cs:185`. Call `Number`; drop each unused `Turkish` field (`Picking/PickListService.Pick.cs:292`, `Operations/CustomerOrderService.Prices.cs:99` still use theirs).
- **Area names:** shared `Contracts/MovementTexts.cs:69` `AreaName`; copy `Stock/MovementRules.cs:334`. For a shelf the shared one is empty, the copy "Raf": `kind == BinKind.Shelf ? "Raf" : MovementTexts.AreaName(kind)`; keep the number for an undefined kind. The Web copies are in issue 07.
- **Tests:** UT `MovementRulesTests`, `OrderRulesTests`; IT `StockPostingEntryTests`, `PickingFormTests`, order tests comparing messages.

## A7 (Inventory part): exports unwrap an endpoint's answer with a cast

- **Principle:** DIP.
- **Places:** `InventoryExportSources.cs:24` `InventoryExport.Value<T>(IResult)`, used at `:374` (`Stock/StorageConditionEndpoints.cs:25` `ListAsync`) and `:396` (`Operations/StockReasonEndpoints.cs:24` `ListAsync`).
- **Harm:** a changed answer type compiles and fails the export with a cast error.
- **Change:** `internal static Task<List<...Info>> ReadAsync(...)` with today's body on each; `ListAsync` returns `Results.Ok(await ReadAsync(...))`; the export calls `ReadAsync`; delete `Value`. Keep the two different `includeInactive` defaults (`StorageConditionEndpoints.cs:28`, `StockReasonEndpoints.cs:32`).
- **Tests:** IT `ExcelExportTests` (keys `muhafaza-durumlari`, `gerekceler`), `StockReasonTests`.

## A8: rate and party checks repeated

- **Principle:** duplicated rule.
- **Rate** (above 0, at most 999.999, six decimals): `Operations/CurrencyRules.cs:24-50` and `Stock/MovementRules.cs:430-438`. Add `MovementRules.IsRate`, `RateMessage`, `MaxRate`; both use them. **No TRY rule in the engine** (only `CurrencyRules` refuses a rate on TRY; callers `Operations/StockOperations.cs:281`, `CustomerOrderService.Orders.cs:357,414`, `CustomerOrderService.Prices.cs:44`, `Receiving/ReceiptService.Lines.cs:291` check with it first). Field names differ on purpose.
- **Customer:** `Operations/StockOperations.cs:203-219` and `Operations/CustomerOrderService.Orders.cs:384-389`.
- **Supplier:** `Operations/StockOperations.cs:222` (text `:89`), `Stock/StockPosting.Context.cs:153-155`, `Receiving/ReceiptService.cs:236`, `Receiving/ReceiptService.Control.cs:79` (text `Receiving/ReceiptRules.cs:27`).
- **Harm:** a new party condition reaches sales and not orders.
- **Change:** new pure `Operations/PartyRules.cs`: `CheckCustomer(PartyReference?)`, `IsActiveSupplier(PartyReference?)`, `SupplierMessage`, `NotCustomerMessage`.
- **Tests:** UT `CurrencyRulesTests`; IT `OrderCreateTests`, `StockExitEndpointTests`, `ReceiptDocumentTests`. None for the inactive-customer text or the engine's rate check: add them first.

## A9: "available stock is Shelf or Gelenler" (small version only)

- **Principle:** duplicated rule.
- **In memory:** `Stock/MovementRules.cs:42`, `Stock/StockPosting.Allocation.cs:49`, `Stock/StockPosting.Reverse.cs:109`, `Stock/StockAvailability.cs:121`, `Stock/StockReadEndpoints.cs:77`, `Orders/OrderRules.cs:51`. **In queries:** `Stock/StockAvailability.cs:46,54`, `Stock/StockPicker.cs:108,136`, `Orders/AllocationStore.cs:102`, `Orders/OrderWaiting.cs:40`, `Purchasing/PurchaseStock.cs:61`, `PutBacks/HeldShelves.cs:190`; Reporting `Idle/IdleStockQueries.cs:126`, `Packaging/OpenPackagingQueries.cs:97`, `Stock/StockStatusQueries.cs:59,305`. **Another rule, do not merge:** `Picking/PickListService.Pick.cs:183`, `Picking/PickListService.Miss.cs:41`.
- **Harm:** a further sellable area would be sold by one screen and not allocated by another.
- **Change:** `BinKinds.IsAvailable(BinKind)` next to `enum BinKind` in `Contracts/BinContracts.cs`; use it in memory, name it in a comment at the query places. Queries do not change.
- **Tests:** IT `StockAvailabilityTests` (`Available_is_shelves_and_Gelenler_and_the_areas_stand_apart`), `StockAllocationTests`, `PurchaseStockTests`; UT `AllocationPolicyTests`, `OrderRulesTests`.

## B9: dead count rules (the clock half is under A6)

- **Principle:** one rule in two places; the unused copy gives false confidence.
- **Places:** `Counts/CountRules.cs:~131-139` `CanEditLines`, `CanSubmit`, `CanReturn`, `CanApprove`, `CanCancel` have no caller in `src`. Real rules: `Counts/CountService.Lines.cs:192`, `CountService.Close.cs:26-32, 203-214, 388, 448-464`.
- **Harm:** `CountRulesTests.cs:42-47` stays green when the real transitions change.
- **Change:** delete the five methods and their asserts, **in their own commit**; keep `IsOpen`.
- **Tests:** `CountSubmitTests`, `CountApproveTests`, `CountReturnCancelTests` cover the real transitions.

## B10: putaway has its own result mapping

- **Principle:** duplicated rule.
- **Places:** `Putaway/PutawayService.Shelve.cs:~222-226` against `Operations/StockOperations.cs:113-125` (`FindKeyedAsync`); `Shelve.cs:~246-248` against `StockOperations.cs:392-394` (`ToResult`), identical.
- **Harm:** a new field in `OperationResultLine` misses shelving.
- **Change:** delete the private `ToResult`, call `StockOperations.ToResult`; leave the key lookup and the `ReplayAsync` mapping.
- **Tests:** `PutawayShelveTests`.

## Comments

- 2026-12-31: Done, with three guards in OneHomeTests (426fade). In CancelAsync the area is now an SQL parameter instead of a literal; the rule is the same.
