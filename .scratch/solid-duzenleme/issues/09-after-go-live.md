# 09 - After go-live: central write paths

Status: resolved
Blocked by: nothing (the owner decided on 2026-12-31 to do it before go-live)

See `../spec.md` for the rules that must hold. Deferred because these are the central write paths: benefit M, risk M-H, and nothing in daily use is worse without them. Line numbers are from `ae8e5f2` and will have moved after issues 01-08.

Inventory paths are relative to `src/Modules/Inventory/Otomasyon.Modules.Inventory/`; `CAT/` = `src/Modules/Catalog/Otomasyon.Modules.Catalog/`.

## A10: CustomerOrderService reads and writes in one class

- **Principle:** SRP.
- **Places:** 10 partial files, about 2,763 lines, 16 dependencies (`Operations/CustomerOrderService.cs:37-53`). Reading: `CustomerOrderService.Read.cs`, `.Outgoing.cs`, `FetchesAsync` at `.Fetch.cs:251`. Pure read users take the whole class: `InventoryExportSources.cs:200` `OrderExportSource`, `Picking/PickListExportSources.cs:103` `OutgoingExportSource`; `Notifications/NotificationReader.cs` uses static `AwaitingDeliveryAsync`.
- **Harm:** a new order-list column edits the class that allocates and delivers stock.
- **Change:** `Operations/OrderReader.cs` (+ `.Outgoing.cs`): `ListAsync`, `RepairFilteredAsync`, `FilteredAsync`, `DetailAsync`, `SummaryAsync`, `RepeatedAsync`, `AwaitingDeliveryAsync`, `ToPick`, `ReadDetailAsync`, `HeadersAsync`, `FetchesAsync`, `OutgoingAsync`, `WithGoodsWaiting`, and the repair (`RepairAsync`, `CloseEmptyAsync`, `RepairDocumentAsync`, `RepairedAsync`). The writer gets the reader injected; the reader shares the scoped `InventoryDbContext`, or detail reads leave the transaction. The writer keeps about 14 dependencies and the reader still writes; do not split the writes further. Needs A3 (issue 05).
- **Tests:** `OrderReadTests`, `OrderTableTests`, `OrderCreateTests`, `OrderChangeTests`, `OrderCancelTests`, `OrderFetchTests`, `DeliveryScreenTests`, `InventoryExportSnapshotTests:231` (needs an edit).

## C8: ProductWriter looks up every reference in two ways

- **Principle:** SRP; one rule in two variants.
- **Places:** `CAT/Writing/ProductWriter.cs`: 11 dependencies, mutable `opened` and `bulk`; forks at lines 433, 602, 619, 624, 633, 667, 728, 737, 759, 805, 818, 889; bulk loading and state 335-491; brand rule in SQL and in memory 624-628; comment 372-377.
- **Harm:** a condition added to one side makes screen and Excel accept different cards, and single-save tests miss it.
- **Change:** `CAT/Writing/CardReferences.cs`, internal `ICardReferences` with two implementations: `QueriedReferences` (screen) and `PreloadedReferences` (today's `BulkState`, `BeginBulkAsync`, `LoadLookupsAsync`, `BulkParseAsync`, `BulkBaseCodeAsync`). Members: `CategoryOfBaseCodeAsync`, `CategoryExistsAsync`, `BrandAllowedAsync(brandId, currentBrandId)`, `UnitsExistAsync`, `SupplierAsync`, `ParseAsync`, `FindBaseCodeAsync`, `BarcodeOwnerAsync`, `BranchExistsAsync`, `BaseCodeOpened`. `ApplyAsync` has one path; rules and texts stay. Keep query counts, `ForgetOpenedAfter`, the separate reads of dry run and write, and the bulk-only message "dosyada başka bir kartta da yazılı". This is the only write path for cards (ADR 0008, 0012).
- **Tests first:** one table of bad cards run through both paths, expecting equal refusals.
- **Existing tests:** `ProductWriterTests`, `ProductWriterBulkTests` (`Barcodes_and_suppliers_are_read_once_per_call_not_once_per_card`, `Updates_carrying_their_base_code_are_checked_without_a_query_per_card`), `ProductTests`, `ExcelProductImportTests`, `OpeningCardsTests`, `OpeningStockImportTests`.

## A4 = B2: the "one transaction, a deadlock starts it over" loop is copied

- **Principle:** duplicated helper.
- **Places:** `Distribution/DistributionListService.cs:234-272`, `Counts/CountRoundService.cs:166-204`, `Picking/PickListService.Miss.cs:103-138`, `Operations/CustomerOrderService.Orders.cs:651-715`, `Transfers/TransferService.cs:248-283`, `Picking/PickListService.cs:137-165`. The engine's loop (`Stock/StockPosting.Write.cs:39-160`) is separate and stays.
- **Differences:**

| Copy | Unique index: same form | Unique index: start over | Counts notifications apart | Clears tracker when refused |
|---|---|---|---|---|
| DistributionList | `PrimaryKey` to Busy | `OpenOrderIndex` | - | yes |
| CountRound | `PrimaryKey` to Busy | `OpenBranchIndex` | - | yes |
| Miss | `MissPrimaryKey` to KeyReused | - | - | yes |
| CustomerOrder | three keys to Busy | - (`OrderMoved` counts) | yes, max 32 | yes |
| Transfer | none | - | yes | no |
| UnderTransfer | handled inside `open` | - | - | on deadlock only |

  `PickListService.cs` returns a `PickOutcome`, commits only when created, and never clears at the start. Delay: `Random(5,25) * attempt` in the simple ones, `* Math.Min(sum, MaxAttempts)` in the notification ones. ADR 0026 requires the separate count; ADR 0007, 0016 give the differences meaning.
- **Harm:** a change to retry policy is made in six or seven places.
- **Tests first:** no test forces a deadlock and checks the retry. Write that first.
- **Change:** one static helper (`RetriedTransaction`). The reports differ and the decisions do not choose: A puts it in `Persistence/` and converts only the first three (Distribution, CountRound, Miss); B puts it in `Stock/` and converts Round, Distribution, Miss, then Transfer and Order, `PickListService.cs` last. Start with the three both share; go further only if no difference above is lost.
- **Tests:** `DistributionListTests`, `DistributionListCloseTests`, `CountRoundTests` (deadlock watch), `CountTaskConcurrencyTests`, `TransferConcurrencyTests`, `OrderFetchConcurrencyTests`, `PickingConcurrencyTests`.

## E-4: CountPage contains the "where do I count next" search

- **Principle:** SRP.
- **Places:** `src/Web/Otomasyon.Web.Ui/Pages/Counts/CountPage.razor`: `FindWaitingAsync` 665, `FindNextAsync` 737, `OpenRoundAsync` 766 (called from `NextApprovalAsync` 638 and `NextShelfAsync` 686); related `FindRoundAsync` 373.
- **Harm:** a change to the shelf order of a full count is made next to the save logic, in the page with most state.
- **Change:** `Pages/Counts/CountRoute.cs`, a plain class built by the page from `ICountsClient` and `ICountRoundsClient`, taking the three methods: reads only, same results. Navigation, snackbars, `busy` and `FindRoundAsync` stay.
- **Tests:** `CountRoundScreenTests`, `CountAreaScreenTests`, `LeftPageTests`, `CountFlowTests`, `UnreadNumberTests`.
## Comments

- 2026-12-31: The owner decided to do this before go-live, not after it. Done, all four.
- A4 = B2: `Stock/StepRetry.cs` was extended instead of a new `RetriedTransaction`. All six copies use it, none left alone; the engine's loop (`StockPosting.Write.cs`) is untouched. Tests first: 55e4eac (`DocumentDeadlockTests`, real deadlocks), 0063ebe (from the review). Conversions: c6ab920 (StepRetry, distribution lists), 666daf8 (full counts), 5f1c659 (marks of goods not found), 7c546d0 (pick list of a transfer), ef97773 (transfer), cc3aaba (order). Starting a full count over on `OpenBranchIndex` has no test: the range lock keeps the index from being met, and no way was found to meet it from outside.
- A10: deceec8 (pure moves), 5419493 (`Operations/OrderReader.cs`, `.Outgoing.cs`; the writer has 14 dependencies, the reader 11). No detail read was inside a transaction, before or after.
- C8: 8becbf6 and 031df2f (tests first; the two older query-count tests had compared 0 with 0), 0086e69 (`Writing/CardReferences.cs`; `ProductWriter` has 8 dependencies, not 11). Review fix 9cbab81, bbfbd22: a barcode the database takes for another one is refused in its own row by the dry run (`Writing/BarcodeSpellings.cs`).
- E-4: a73f50a (tests), 4beb7c3 (`Pages/Counts/CountRoute.cs`). The declined shelf, the count id and the kind of place are now taken at the press, not after the read; harmless.
- Harmless differences in A4: no wait after the last attempt (a caller who hangs up just then gets Busy, not a cancellation); a transfer also clears the tracker after its last lost attempt; the pick list of a transfer clears it after the transaction is disposed, not before; `BeginTransactionAsync` is inside the retried step.
- Tests: full run on e1eb849 6819 / 6807 passed / 0 failed / 12 skipped. Race and deadlock classes 5 times in a row, 271 tests each, 0 failed (on 0751eac, same server code).
- Speed (34897e7 against 1ecd19a): equal; median ratios new/old 0.95-1.04 for reads and 0.94-1.03 for writes, one user at a time.
