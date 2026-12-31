# 07 - UI rules

Status: resolved

See `../spec.md` for the rules that must hold, the web test constraints included. Paths are relative to `src/Web/Otomasyon.Web.Ui` unless they start with `src/`.

## E-3: ProductFormDialog holds catalog reading rules

- **Principle:** SRP.
- **Places:** `Pages/Catalog/ProductFormDialog.razor`: `BaseCodeNote` 586-612, `SelectedWithoutSize` 614, `AffixTitle` 580, `EquivalentLists` 546, `ReadingLists` 549, `EquivalentsCut` 555, `EquivalentCount` 558.
- **Harm:** `BaseCodeNote` is a six-outcome decision that says whether saving opens a new base code; only one text is touched by a test, and as absent (`ListCutScreenTests:243`). A changed parse status silently says the wrong thing.
- **Change:** `Catalog/BaseCodeNotes.cs`, static `Of(DesignationPreview read, Guid? chosenId, BaseCodeSummary? chosen, IReadOnlyList<BaseCodeSummary> known)` returning the same `(string Text, Color Color)?`; `Catalog/EquivalentRows.cs` for the equivalents helpers. `SaveAsync` (678), loading and markup stay. Texts letter for letter.
- **Tests:** one test per branch of the note; `ProductFormWindowTests`, `ListCutScreenTests`, `UnreadNumberTests`.

## E-5: permission and operation of an action are repeated, with a hiding default

- **Principle:** OCP.
- **Places:** home `Inventory/IStockOperationsClient.cs:58` `StockOperationRoutes.PermissionOf(kind)` (throws on unknown; used by `StockEntryPage:193`, `StockMovePage:127`). Copies: `Pages/Operations/QuickOperationPage.razor:224` (`PermissionOf`), 515-522 (switch in save); `Pages/Operations/StockExitPage.razor:208` (`PermissionOf`), 216 (`KindOf`). Each ends in `_ =>`.
- **Harm:** a new quick action with a forgotten switch would post as a shelf move, or as internal use, without an error.
- **Change:** in each page one `KindOf(action)` returning `StockOperationKind?` (null for Reserve, every member named, throw otherwise); permission is `KindOf(a) is { } kind ? StockOperationRoutes.PermissionOf(kind) : InventoryPermissions.ReservationsCreate`; the save uses the same `KindOf`.
- **Tests:** theory: every enum member has the expected permission and kind; `SaleScreenTests`, `CounterFetchScreenTests`.

## E-6: Istanbul time and the moment format are copied

- **Principle:** duplicated rule.
- **Places:** home `src/BuildingBlocks/Otomasyon.SharedKernel/IstanbulTime.cs`. Own lookups: `Operations/ReservationDates.cs:12-28`, `Operations/CountTexts.cs:92, 243-256`. Inline copies of `OperationTexts.Time` (`Operations/OperationTexts.cs:26`): `Pages/Orders/OrderDetailPage.razor:73, 353`, `Pages/Orders/OrdersPage.razor:106`, `Pages/Putaway/PutawayListsPage.razor:114`, `Pages/Putaway/PutawayDetailPage.razor:237`, `Pages/Devices/DevicesPage.razor:228`.
- **Harm:** the copies handle missing zone data differently; a later decision on screen time (E-bug-4) must find six inline copies.
- **Change:** `ReservationDates.Today(now)` becomes `IstanbulTime.DayOf(now)`; `CountTexts.Moment` uses `IstanbulTime.Of(moment)` with the same format; delete both lookups; the inline copies call `OperationTexts.Time` (DevicesPage keeps its "—"). **`OperationTexts.Time` itself is unchanged.**
- **Tests:** `CountTextsTests.Moments_are_written_in_Istanbul_time`, `OperationUiStateTests.The_date_pickers_count_today_in_Istanbul_whatever_the_devices_zone`, `OperationTextsTests`.

## E-7: "may the user operate here" when the location list cannot be read

- **Principle:** duplicated rule.
- **Places:** `Pages/Orders/OrderDetailPage.razor:407, 442`, `Pages/Putaway/PutawayDetailPage.razor:235, 256`, `Pages/Receiving/ReceiptDetailPage.razor:273` (through `PutawayScreen.MayOpenAt`). Different, **leave:** `Pages/Deliveries/OutgoingPage.razor:242`, `Pages/Counts/CountPage.razor:287`, `Search/ProductDetailDialog.razor:197`.
- **Harm:** the rule (list not read: show buttons, let the API refuse) is not obvious; a new page easily picks the other default.
- **Change:** `Inventory/OperableBranches.cs`, built from `ApiResult<IReadOnlyList<BinBranchSummary>>` with `bool Allows(Guid branchId)`; used by the first three; takes over `PutawayScreen.MayOpenAt`.
- **Tests:** `OrderFetchScreenTests`, `DeliveryScreenTests`, `TakeOverAndDeliverScreenTests`; PutawayDetailPage and ReceiptDetailPage have none: add them first.

## E-8: list filters are written once for the screen and once for Excel

- **Principle:** duplicated rule.
- **Places (query record / page Excel query):** `Inventory/ICountsClient.cs:19, 71` / `CountsPage.razor:129`, `CountDifferencesPage.razor:100`; `MissingQuery` (`ICountsClient.cs:107`) / `MissingPage.razor:119`; `Inventory/IDeliveryNotesClient.cs:31` / `DeliveryNotesPage.razor:120`; `Inventory/IOrdersClient.cs:57, 87` / `OrdersPage.razor:147`, `OutgoingPage.razor:221`; `Inventory/IPickingClient.cs:18` / `PickListsPage.razor:180`; `Inventory/IPutawayClient.cs:18` / `PutawayListsPage.razor:158`; `Inventory/IReceiptsClient.cs:42, 72` / `ReceiptsPage.razor:181`, `DiscrepanciesPage.razor:134`; `Inventory/ITransfersClient.cs:81` / `TransfersPage.razor:146`; `Inventory/IReplenishmentClient.cs:18` / `MinMaxPage.razor:112`. Good pattern: `Reports/IReportsClient.cs:61-131` (used at `MovementHistoryPage.razor:270`, `StockStatusPage.razor:262`).
- **Harm:** a filter forgotten in `ExportQuery()` gives an Excel file with more rows than the list, silently. No drift today.
- **Change:** `string? Filters()` on each record, built with `ExcelQuery.Of`; the page returns `Query(0).Filters()`; `ToQueryString()` is state/skip/take plus filters. **Tests pin the order of the query string** (e.g. `state=pending&skip=0&take=50&branchId=..&q=..`): head first, then filters without `state`; `Filters()` adds `state`. Remove the hand-written `parts` blocks and `ReceiptQueries`. The `Query(...)` builders at `src/Web/Otomasyon.Web.Client/HttpCatalogClient.cs:70` and `HttpEquivalenceClient.cs:109` do not trim and `ExcelQuery` does: leave them unless the result is identical.
- **Tests:** `CountTextsTests` 275-280, `DeliveryScreenTests` 219-222, `OrderScreenTests` 29, `PickingScreenTests` 553-554, `MissingReportTests` 259, `ReplenishmentScreenTests` 68, `TransferScreenTests`; add one per record: every list filter is in `Filters()`.

## A6 (UI part): quantity text and area names

- **Principle:** duplicated helper.
- **Places:** `Search/ISearchClient.cs:128` (copy of `MovementTexts.Number`, `src/Modules/Inventory/Otomasyon.Modules.Inventory.Contracts/MovementTexts.cs:171`); `Inventory/IInventoryClient.cs:43` `BinNames.KindOf` (copy of `MovementTexts.AreaName`, `:69`).
- **Harm:** a changed format or area name is made in some places only.
- **Change:** call `Number`; `kind == BinKind.Shelf ? "Raf" : MovementTexts.AreaName(kind)`, keeping the output for an undefined kind.
- **Tests:** existing screen tests; add a `KindOf` theory over every kind first.

## Comments

- 2026-12-31: Done: a3534c5 to 3774597, 762a1d9. The Query builders of HttpCatalogClient and HttpEquivalenceClient stay: ExcelQuery would trim their text.
