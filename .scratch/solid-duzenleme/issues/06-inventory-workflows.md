# 06 - Inventory workflows

Status: resolved

See `../spec.md` for the rules that must hold. Paths are relative to `src/Modules/Inventory/Otomasyon.Modules.Inventory/` unless they start with `src/`. `IT` = `tests/Otomasyon.IntegrationTests`.

## A5: the reversal endpoint is a workflow

- **Principle:** SRP.
- **Places:** `Operations/MovementReversalEndpoints.cs:36-137`: refuses receipts, checks reason and note, posts, maps the engine failure to a status, repairs the document per kind, publishes up to six live signals.
- **Harm:** a new document kind needs a branch that is easy to forget, silently. The repair order (order, then pick lists) is testable only through HTTP.
- **Change:** new `Operations/MovementReversalService.cs`, `internal sealed class MovementReversalService(InventoryDbContext, IStockPosting, CustomerOrderService, PutawayService, PickListService, ICurrentUser)` with `ReverseAsync(Guid id, ReverseMovementRequest, ct)` returning `(ReverseMovementResult? Value, OperationProblem? Problem, IReadOnlyList<LiveSignal> Signals)`, holding all checks, failure mapping and `RepairAsync`. The endpoint keeps route, permission, publishing the signals in the same order through `LiveFilters.Publish(http, ...)`, and HTTP answers; a missing user still answers `Results.Unauthorized()` with no body. Register in `InventoryModule.cs` next to line 46. No interface per document kind.
- **Tests:** `MovementReversalEndpointTests`, `StockReversalTests`, `PickingReturnTests`, `LiveWorkSignalTests`, `LiveTransferSignalTests`. Check that each branch's signals are asserted; add what is missing first.

## B1, transfer half only: status words written twice

- **Principle:** one rule in several places.
- **Places:** `Transfers/TransferExportSources.cs:46-53`; `src/Web/Otomasyon.Web.Ui/Inventory/TransferScreen.cs:111-117`.
- **Harm:** a new status has to be added in each copy.
- **Change:** `TransferStatusTexts.Name(TransferStatus)` in `src/Modules/Inventory/Otomasyon.Modules.Inventory.Contracts/TransferContracts.cs`; both call it. The copies differ only for an undefined value: keep each output. Leave `OrderScreen.cs:118`.
- **Not here:** the count half (`InventoryExportSources.cs:42-48`, `src/Web/Otomasyon.Web.Ui/Operations/CountTexts.cs:49-56`) changes a printed text: issue 10, B-bug-1.
- **Tests:** `TransferWorkTests.The_files_write_the_transfers_and_their_products_as_the_screen_shows_them`.

## B7: a transfer's figures are computed for the page and again for Excel

- **Principle:** one rule in several places.
- **Places:** `Transfers/TransferService.Read.cs:~96-160` with `TransferService.Movements.cs:27` (`AddedLater`), and `Transfers/TransferService.Export.cs:31-76`. "Toplanan" a third time: `src/Web/Otomasyon.Web.Ui/Inventory/TransferScreen.cs:197` (`InOutgoing + Sent - Added`) and `TransferService.Export.cs:~68`; they agree today.
- **Repeated rules:** later goods are a dispatch that did not leave Gidecekler; unasked products follow with quantity 0 in first-moved order; sent, received, kept, lost, on the way by movement kind; picked is hidden from who does not see the sender.
- **Harm:** a new movement kind needs both edits, or screen and file disagree.
- **Change:** pure `Transfers/TransferFigures.cs` made from (kind, left Gidecekler, quantity) and (area, quantity) of one product, with `Sent`, `Added`, `Received`, `Kept`, `Lost`, `OnTheWay`, `InOutgoing`, `Picked`, and static `WithUnasked(lines, moved)`. The two sets of queries stay.
- **Tests:** `TransferWorkTests.The_files_write_the_transfers_and_their_products_as_the_screen_shows_them`, `TransferDocumentTests.The_detail_says_what_was_sent_what_came_and_what_is_still_on_the_way`, `TransferSurplusTests`, `TransferScreenTests`.

## B8: "one price per product and lot" is decided inside database code

- **Principle:** SRP, one rule in two places.
- **Places:** `Receiving/ReceiptService.Lines.cs:~72-105` (price or refusal) and `~168-198` (fill or empty the lot's other lines); `Receiving/ReceiptService.Control.cs:68-78` (safety net).
- **Harm:** this decides what goods cost, and the cases are testable only through HTTP and a database.
- **Tests first:** unit tests of today's behaviour.
- **Change:** pure `Receiving/ReceiptLotPrice.cs`: `Decide(sent, mayCost, clear, stored price and lot, new lot, the lot's price)` returns price, whether to fill, whether to empty, or field and message; `FirstConflict(lines)` for the control. The service keeps queries and updates.
- **Existing tests:** `ReceiptDocumentTests` (`The_lines_of_one_product_and_lot_keep_one_price`, `A_lot_change_without_the_cost_permission_keeps_one_price_per_product_and_lot`, `A_price_emptied_on_purpose_is_emptied_for_its_product_and_lot`, `A_price_needs_the_cost_permission_...`), `ReceiptControlTests` (line 84).

## B6: "what the form asks for, in base units" copied between transfers and orders

- **Principle:** one rule in several places.
- **Places:** `Transfers/TransferService.cs:~312-372` and `Operations/CustomerOrderService.Orders.cs:~287-367`. Relatives, **not included:** `Counts/CountService.Lines.cs:209-274`, `Stock/StockPosting.Context.cs:~90-132`.
- **Same steps:** empty form, null line, card found, not serial-tracked, quantity valid, unit belongs to card, convert, add up per product.
- **Differences:** line limit and its message; the order refuses shelf fields, reads a price and keeps the typed unit.
- **Harm:** a new card rule would reach one of them only.
- **Change:** `Operations/FormLineUnits.cs`, per line: product, unit id, quantity, factors in; base quantity or (field, message) out. Covers only serial, quantity, unit, conversion. **Two-step method**, so the order's shelf-field check keeps its place between "serial" and "quantity". List checks, prices and merging stay.
- **Tests:** `TransferDocumentTests.What_is_wrong_in_the_form_is_named_and_costs_no_number`, `A_quantity_in_another_unit_is_kept_in_the_base_unit`, `OrderCreateTests`, `StockQuantityRulesTests`.

## Comments

- 2026-12-31: Done: 48a0089 to f4a4198; c9c31d0 gives the reversal its old signal moments back. TransferScreen.Picked in Web.Ui keeps its own formula: it cannot see the internal type.
