# 10 - Possible bugs (fixed)

Status: resolved

Found by reading the code in the survey at `ae8e5f2`. **None was reproduced, except F-bug-1 at the end.** Each fix changes behaviour, so none belongs to issues 01-09. Reproduce with a failing test before fixing. The "fix" lines are proposals.

`W/` = `src/Web/Otomasyon.Web.Ui/`, `INV/` = `src/Modules/Inventory/Otomasyon.Modules.Inventory/`, `CAT/` = `src/Modules/Catalog/Otomasyon.Modules.Catalog/`, `REP/` = `src/Modules/Reporting/Otomasyon.Modules.Reporting/`, `IDN/` = `src/Modules/Identity/Otomasyon.Modules.Identity/`.

## E-bug-1: the address and the list can disagree (with E-2)

- **User sees:** filter a page (address A), open it with other filters (B), press Back: the address says A, the list shows B.
- **Evidence:** `W/Pages/Movements/MovementHistoryPage.razor:314`, `W/Pages/Stock/StockStatusPage.razor:310`, `W/Pages/Stock/BinContentsReportPage.razor:180` never reset `written`; `W/Reports/ReportListPage.cs:172-173` does.
- **Severity:** M.
- **Fix:** E-2: `W/Reports/FilterAddress.cs` owning `written` and the page path, with `bool IsNews(string location)` (uses `ReportTexts.SameAddress`, resets `written` on news) and `Write(NavigationManager, string)`, used by all four. Original: `ReportListPage.cs:163-180`; copies: `MovementHistoryPage.razor:312-325, 477`, `StockStatusPage.razor:308-321, 475`, `BinContentsReportPage.razor:178 ff, 250`. Do not move the three pages onto `ReportListPage`. BinContentsReportPage has no test.
- **Waiting refactoring:** E-2.

## E-bug-2: an earlier tab's slow answer ends the newer list's loading

- **User sees:** on the Counts page "Daha fazla" is enabled while the list is still loading, and a live signal may read in parallel.
- **Evidence:** `W/Pages/Counts/CountsPage.razor:262-273`: `loading = false` runs even when `mine != generation`.
- **Severity:** L.
- **Fix:** end loading only for the current generation.
- **Waiting refactoring:** none (CountsPage is not among the E-1 pages).

## E-bug-3: detail pages accept late answers

- **User sees:** another document's late answer, or an older state replacing the newer one; the next action gets a 409.
- **Evidence:** `W/Pages/Orders/OrderDetailPage.razor:447` (also `PutawayDetailPage` 260, `ReceiptDetailPage` 278, `PickListDetailPage` 225) assigns without checking `Id`; live reads (`OrderDetailPage:455`) check `Id` only. `TransferDetailPage` checks; `CountRoundDetailPage` (`LatestRead`) is right.
- **Severity:** M.
- **Fix:** use the `LatestRead` pattern on those pages.
- **Waiting refactoring:** none.

## E-bug-4: two clocks

- **User sees:** on a device in another zone, one event has two different times (orders, putaway, transfers, prints against movement history and counts). A receipt date starts at the device's day.
- **Evidence:** `OperationTexts.Time` (`W/Operations/OperationTexts.cs:26`) uses the device zone; `CountTexts.Moment` uses Istanbul; `OperationLineModel.ReceiptDate`.
- **Severity:** L. A decision.
- **Fix:** if all screens should show Istanbul time, change `OperationTexts.Time` and the receipt date start.
- **Waiting refactoring:** none; E-6 (issue 07) makes it a one-place change.

## E-bug-5: quick address changes can mix filters

- **User sees:** filters from two addresses mixed on Movements, Stock status or Bin contents.
- **Evidence:** `ReadAddressAsync` of the three pages in E-bug-1 sets filters across awaits with no overtaken check.
- **Severity:** L.
- **Fix:** an overtaken check after each await.
- **Waiting refactoring:** E-2 (same code).

## E-bug-6: Raf Sorgula does not find "Hasarlı" (with E-9)

- **User sees:** typing "Hasarlı" in Raf Sorgula finds nothing, though every other shelf box accepts it.
- **Evidence:** `W/Pages/Stock/BinQueryPage.razor:220` sends `ToUpperInvariant()`, giving `HASARLı`; `W/Operations/BinInput.cs:29-52` has the Turkish names (`CodeOf`).
- **Severity:** L.
- **Fix:** E-9: in `QueryAsync` (`BinQueryPage.razor:200-235`, messages retyped at 215 and 224) call `BinInput.Read(text, BinLabel.TryParse(text, out _, out _) ? null : branch?.Code)`. Null for a full label matters: Raf Sorgula may open any location's shelf. Add a test (area name, bare code, another location's label, unreadable label).
- **Waiting refactoring:** E-9.

## E-bug-7: minor screen faults

- **User sees:** (a) an old error stays above the list after a successful "Daha fazla" on most E-1 pages; (b) OrdersPage and CountsPage lose the tab counts when only the summary read fails (ReceiptsPage keeps them); (c) CountPage shows a count as read-only, without a message, when the location list cannot be read.
- **Evidence:** (a) the pages of issue 08; (b) `OrdersPage`, `CountsPage`; (c) `W/Pages/Counts/CountPage.razor:287`.
- **Severity:** minor.
- **Fix:** (a) clear the error on success everywhere, then drop the flag of E-1; (b) keep the counts; (c) show a message, or allow and let the API refuse.
- **Waiting refactoring:** unifying E-1's flag (a); E-7 leaves (c) alone.

## B-bug-1: the count export writes "Cancelled" in English (with the count half of B1)

- **User sees:** "Excel'e aktar" on cancelled or all counts shows "Cancelled" under "Durum"; the screen says "İptal".
- **Evidence:** confirmed by reading. `INV/InventoryExportSources.cs:42-48` has no case for `CountStatus.Cancelled`; `W/Operations/CountTexts.cs:49-56` (:54); `INV/Counts/CountService.Read.cs:18, 67-74` accepts `cancelled` and `all`.
- **Severity:** reports rate the fix benefit H, risk L.
- **Fix:** `CountStatusTexts.Name(CountStatus)` in `Otomasyon.Modules.Inventory.Contracts/CountContracts.cs`, used by both. Add an export test with a cancelled count.
- **Waiting refactoring:** B1, count half.

## B-bug-2: a receipt cancelled twice at once can answer "stale"

- **User sees:** the second caller gets 409 "stale" instead of the cancelled receipt (data is right). Only when the control wrote no movement.
- **Evidence:** `INV/Receiving/ReceiptService.Decisions.cs:300-306` against `:313-317`.
- **Severity:** low.
- **Fix:** look whether the receipt is already cancelled first, as the movement path does.
- **Waiting refactoring:** none.

## B-bug-3: the source document is checked in three ways

- **User sees:** for a wrong source, an empty list or "nothing to shelve" instead of "wrong source".
- **Evidence:** `INV/Putaway/PutawayService.Read.cs:36-40` accepts `PutawayList` and undefined numbers; `PutawayService.cs:105` refuses `PutawayList` only; `INV/Transfers/TransferService.Incoming.cs:36` refuses both.
- **Severity:** low.
- **Fix:** one check that refuses both, used by all three.
- **Waiting refactoring:** none.

## B-bug-4: a deadlock in a count or receipt step without a movement is not retried

- **User sees:** a server error instead of a retry. Unproven; ADR 0010 and 0015 prevent these deadlocks by lock order.
- **Evidence:** `INV/Counts/CountService.cs:93`, `CountService.Close.cs:34, 326, 386, 460`, `CountService.Lines.cs:60, 136, 173`, `INV/Receiving/ReceiptService.Control.cs:181`, `ReceiptService.Decisions.cs:302, 388`, `ReceiptService.Lines.cs:49, 225`; no `EnableRetryOnFailure` or 1205 handler found.
- **Severity:** a missing safety net, not a known failure.
- **Fix:** run these steps through the retry helper of A4 = B2 (issue 09).
- **Waiting refactoring:** none; the fix itself is cheap only after A4 = B2.

## A-bug-1: last sale price can add quantities sold at different rates

- **User sees:** one rate shown beside a quantity that was partly sold at another rate.
- **Evidence:** `INV/Operations/StockOperationReadEndpoints.cs:81-82` groups on `UnitPrice`, `PriceCurrency`, `EnteredUnitId`, not `PriceRate`. Not confirmed that a form can send one product twice with two rates. `LastSalePriceTests` has no rate case.
- **Severity:** low; only the shown quantity.
- **Fix:** match `PriceRate` too.
- **Waiting refactoring:** none.

## C-bug-1: a Koşullu card exception can be listed twice

- **User sees:** the same card under both Exact and Conditional on the Eşdeğerler panel (search shows it once).
- **Evidence:** `CAT/Equivalence/EquivalenceQueryEndpoints.cs:72` leaves out only Değil and Eşdeğer; `:95-97` adds every Koşullu; comment `:41-46`.
- **Severity:** M/L.
- **Fix:** leave Koşullu exception cards out of the exact list.
- **Waiting refactoring:** merging the SQL and in-memory equivalents (`EquivalenceQueryEndpoints.cs:47-145`, `CAT/Search/SearchEngine.cs:450-546`).

## C-bug-2: a Değil exception does not remove a card from the panel's Grup list

- **User sees:** the card under Grup on the panel but not in search.
- **Evidence:** `CAT/Equivalence/EquivalenceQueryEndpoints.cs:103` has no filter; `CAT/Search/SearchEngine.cs:470-479`, `:637` do.
- **Severity:** L. The owner decides which is right.
- **Fix:** make the panel or the search follow the chosen answer.
- **Waiting refactoring:** the same merge as C-bug-1.

## C-bug-3: loading the default dictionary can create refused chained pairs

- **User sees:** a wanted equivalence is not found, and later edits of those pairs may be refused.
- **Evidence:** `CAT/Equivalence/EquivalenceDefaultsLoader.cs:268-283` checks same source or exact reverse only; `EquivalenceTableRules.cs:85-88` refuses chains; `BaseCodeResolver.cs:6-10` never follows twice. Example: own `X -> 3206`, then default `3206 -> 5206`. Touches 3206, 5206, UC205, YAR205, UCP205, SY25.
- **Severity:** L.
- **Fix:** have the loader skip pairs that would chain.
- **Waiting refactoring:** none.

## C-bug-4: two belt spellings are one card in some imports only

- **User sees:** Min/Maks and Kart istisnaları answer "Kart bulunamadı" for `SPC 5300 Lw` where product import and opening accept it. Nothing wrong is written.
- **Evidence:** `CAT/Excel/CardLookup.cs:75-85` uses the canonical code; `MinMaxImportTemplate.cs:157` and `ExcelCards` (`EquivalenceExceptionImportTemplates.cs:64`) compare normalized text only.
- **Severity:** L/M.
- **Fix:** canonical belt code in `ExcelCards`.
- **Waiting refactoring:** none; after C2 (issue 03) it is one place.

## C-bug-5 = D-bug-1: a typed ı or İ misses the internal code

- **User sees:** `rsı-000001` finds RSI-000001 in the product picker but not in the product list, its export or the reports. Only prefixes containing I.
- **Evidence:** `ToUpperInvariant` at `CAT/ProductEndpoints.cs:91`, `CAT/Equivalence/EquivalenceTableEndpoints.cs:290` (rule patterns, mostly digits), `REP/Stock/StockStatusQueries.cs:339, 381`, `REP/Sales/SaleQueries.cs:180`, `REP/Purchasing/PurchaseQueries.cs:265`; folding done at `CAT/ProductCatalog.cs:47, 144`.
- **Severity:** L to medium.
- **Fix:** use the shared `CodeNormalizer.UpperTrimmed` there.
- **Waiting refactoring:** none; D-1 = C1 (issue 01) makes it easy and deliberately leaves these.

## D-bug-2: four Catalog edits check the version after the rules

- **User sees:** a stale window whose data also breaks a rule gets the rule error (400) instead of "someone changed it" (409). Nothing is overwritten.
- **Evidence:** ADR 0028 says version first. `CAT/Belts/BeltProfileEndpoints.cs:105` then `:114`; `CAT/Equivalence/AffixEndpoints.cs:126` then `:133`; `EquivalenceExceptionEndpoints.cs:197` then `:205`; `CAT/Writing/ProductWriter.cs:71-83` (not named in the ADR's list).
- **Severity:** low.
- **Fix:** move the version check before the rules.
- **Waiting refactoring:** none.

## D-bug-3: creating a user saves twice without a transaction

- **User sees:** a user without roles, and "name is taken" on retry.
- **Evidence:** `IDN/UserEndpoints.cs:200-203`: `CreateAsync`, then `AddToRolesAsync`.
- **Severity:** low, rare.
- **Fix:** one transaction around both.
- **Waiting refactoring:** none.

## D-bug-4: revoking a device takes no row lock

- **User sees:** if the device is given to an administrator at the same moment, the administrator-device guard may judge the old state.
- **Evidence:** `IDN/Devices/DeviceEndpoints.cs:202-224` against `:92-102` (`OfDeviceAsync`).
- **Severity:** low, tiny window.
- **Fix:** take the same row lock when revoking.
- **Waiting refactoring:** none.

## F-bug-1: a repeated line in a receipt is refused without a word

Seen in the browser on 2026-12-31 (the only one here that was reproduced); it was so before the refactoring. In "Satır ekle" of a receipt, a second line with the same product, lot and muhafaza is refused (400, "Bu ürün aynı lot ve muhafazayla 1. satırda var."), but the window shows nothing and Kaydet seems dead.

Evidence: `ProductPicker.razor` shows its `Error` only while no product is chosen, and `ReceiptLineDialog.razor` counts `productId` as a field shown there, so the message has no other place. Severity M.

Fix: show the message although a product is chosen. No refactoring waits for it.

## Comments

- 2026-12-31: The owner asked for all of them to be fixed. Every one was real; each has a test that failed first, except where the commit or its report says that a red test was not possible. Commits: f34688b..HEAD with "(SOLID-10 ...)", reviewed three times. E-2, E-9 and the count half of B1 came with them.
- Rulings: every shown moment is Istanbul time; a Değil exception wins over a group on the panel, as in the search; when the locations of a count page cannot be read the buttons show and the server decides.
- Deadlocks (B-bug-4): `Stock/StepRetry.cs` runs count and receipt steps, and the edits of shelves and storage conditions, again. The older retry loops use it too since issue 09.
- Seen on the way and left, all low: creating or deleting a shelf has no retry after a deadlock; when the locations or shelves cannot be read, the operation pages and the new order page do not say why (they say there is no location to work at); four report pages drop a failed read of the storage conditions without a word; a receipt still awaiting its control, cancelled twice at once, answers the second with a refusal.
- Also seen in the browser and left, both low: on Stok Giriş a product chosen before the storage conditions arrive keeps an empty condition box (the server saves the default); Raf Sorgula opened again from the menu for the same shelf shows it without writing it in the address.
- 2026-12-31: full run 6525 / 6513 passed / 0 failed / 12 skipped; ten browser checks on a copy of the data, all right.
- 2026-12-31 / 2027-01-01: The faults "seen and left" above are fixed:
  - creating or deleting a shelf (also a pasted or imported list) starts over after a deadlock: 75a4842; review fix e0f3fb9 (a shelf changed while its delete starts over is not deleted);
  - operation pages and the new order page say that locations or shelves could not be read: b70ab50, then 4563006, 9b3c658, 31e2298;
  - the four pages that dropped a failed read of the storage conditions say it: 671e8c3;
  - a receipt awaiting its control, cancelled twice at once, tells the second that it is cancelled already: ac2ba8b;
  - Stok Giriş fills in the default condition: 3751330; Raf Sorgula opened again from the menu starts empty: 609e897.
- Found and fixed on the way (SOLID-11):
  - Most important: a late background answer changed a form already sent, so a retry after a lost answer could book twice. 6ec72b5, then 59509a3 (`IdempotencyKeyHolder.Holds` is asked at the moment of the late answer), a781a3c, 8a6854f.
  - A barcode with unusual characters passed the dry run and the whole part was refused at the write: 9cbab81.
  - List pages, the order detail and the product window say "locations could not be read": cc350d0, 467d3cb.
  - A shelf dropped because it is not of the chosen location is now said, and nothing is taken from a suggested one instead: 6c1c576 (the dropping on a late read came with e28ef42).
  - Raflar and Ürün Ara, left while still reading, pulled the user back: 732b984.
  - Stok Çıkış failed when a line was added or deleted while it asked for the lines: 4762076.
  - A refusal in the product card dialog was hidden below the visible part; the message now stands beside the buttons in 25 dialogs: e1eb849 (review: 0 critical, 0 important, 5 minor; only the product dialog was looked at in the browser).
- 2027-01-01: Browser check on a copy of the data, all right: order, change of quantity, allocation, picking, delivery, transfer with 3 received and 2 written off by "Kayıp yaz", receipt with a damaged piece, full count with approval and next shelf, product card, product and opening stock import, a stock entry whose answer was lost (booked once), unread locations. Ledger equal to balances.
- Left, all low:
  - Saving pressed while a chosen location is still being stored goes out for the old location, and the form may then be cleared. Fixed on 2027-01-02: 023002ae, b3abc24f, 64d7ac43 (and the rest of 023002ae..ee8ee79d).
  - Picking: another line's chip tapped while "Topla" is being sent may leave the new row without a suggestion.
  - Going back to the first location leaves the dropped shelf's label and its message in the box until the shelf is read again; saving stays stopped.
  - Stok Çıkış: clearing and choosing the product again removes the box with its message, and the new empty box lets the suggested shelf through.
  - Hızlı İşlem: a shelf scanned for a new location and still being looked up when the shelves arrive is dropped without a word. Fixed on 2027-01-02: ad43a08e, d8041559.
  - A form refused before its location's shelves came (Raf Taşı, Muhafaza Değiştir, Hasarlı) is cleared when they come, with the reason. Fixed on 2027-01-02: af5b47c3, ee8ee79d.
  - A shelf delete does not notice an edit made before it was sent (the request carries no version).
  - A controlled receipt cancelled twice at once answers 200, a later cancel 409.
  - A taken barcode is spelled differently by the screen and by a file.
  - Three form dialogs still show their refusal in the part that scrolls: `BeltProfileFormDialog`, `ReceiptLineDialog`, `JobFormDialog`. On a phone held sideways "Tahsisi aşarak devam et" may need a scroll inside the message.
- S37, decided by the owner on 2027-01-01: an Excel row that finds a card by İç kod and gives a Tam kod of another base code stays refused; a Tam kod of the same base code renames the card. Such a change is made on the product screen. Only a comment in `ProductImportTemplate.cs` says "a filled Tam kod renames it"; the template the user sees does not promise it.
