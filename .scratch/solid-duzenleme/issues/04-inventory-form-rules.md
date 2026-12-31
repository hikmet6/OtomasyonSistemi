# 04 - Inventory form rules

Status: resolved

See `../spec.md` for the rules that must hold. Paths are relative to `src/Modules/Inventory/Otomasyon.Modules.Inventory/`. `IT` = `tests/Otomasyon.IntegrationTests`, `UT` = `tests/Otomasyon.Modules.Inventory.Tests`.

Both findings go into **one** new file, `Operations/FormRules.cs` (`internal static class FormRules`): `KeyRequiredMessage`, `CheckKey(string? key)`, `IdOf(prefix, company, key)`, `CheckPage(skip, take, maxTake)`.

## Tests first

- Pin one fixed Guid per prefix in unit tests, computed from the code as it is. Today `CountRulesTests`, `PutawayRulesTests`, `PickRulesTests`, `ShelfMissRulesTests`, `ReservationRulesTests` only compare ids with each other, so a changed format would pass.
- Add paging-refusal tests where none exist: orders, outgoing, pick lists, distribution lists, receipts, putaway skip.

## A1 + B4: the idempotency key check (and the id hash)

- **Principle:** one rule in several places; six features depend on the pick list service for a rule that is not about picking.
- **Check places** (empty: "İşlem anahtarı gerekli."; over `MovementRules.KeyLength`: "İşlem anahtarı en çok N karakter olabilir."; field `idempotencyKey`): `Picking/PickListService.cs:338` `CheckKey`, also called from `Operations/StockOperations.cs:94`, `Distribution/DistributionListService.cs:76`, `Counts/CountRoundService.cs:45`, `Transfers/TransferService.cs:107`, `Transfers/TransferService.Incoming.cs:24`, `Transfers/TransferService.Surplus.cs:43`; `Operations/CustomerOrderService.Orders.cs:487` (private); inline at `Counts/CountService.cs:48-56`, `Counts/CountService.Close.cs:180-188`, `Putaway/PutawayService.cs:70-78`, `Putaway/PutawayService.Shelve.cs:30-38`, `Receiving/ReceiptService.cs:44-52`.
- **Required-text constants:** `Counts/CountRules.cs:23`, `Operations/ReservationRules.cs:33`, `Picking/PickRules.cs:32`, `Putaway/PutawayRules.cs:38`, `Receiving/ReceiptRules.cs:23`.
- **Deliberately different, leave:** `Stock/MovementRules.cs:177-179` (engine accepts null, answers blank with the "en çok" text). `Transfers/TransferService.Steps.cs:237` checks only "required"; the engine checks the length.
- **Hash places** (first 16 bytes of SHA-256 of `prefix:company:key`): `Transfers/TransferRules.cs:28`, `Putaway/PutawayRules.cs:54`, `Receiving/ReceiptRules.cs:96`, `Counts/CountRules.cs:122`, `Counts/CountRoundRules.cs:27`, `Distribution/DistributionListRules.cs:20`, `Operations/ReservationRules.cs:41`, `Picking/PickRules.cs:55`, `Picking/ShelfMissRules.cs:28`.
- **Harm:** a key-rule change is made in one of many places. The ids are stored: "cleaning" one hash copy silently breaks replay of sent forms (ADR 0009, 0010, 0023: prefixes and byte order must not change).
- **Change:** `CheckKey` replaces both methods and the five inline blocks. `IdFor` methods stay, with their prefixes and doc comments, and call `IdOf`. Old message constants may stay as `= FormRules.KeyRequiredMessage` where tests name them.
- **Tests:** IT `StockEndpointIdempotencyTests` (`A_form_without_a_key_is_refused_and_writes_nothing`), `CountRoundTests` (65-character key), `CountStartTests`, `DistributionListTests`, `PutawayOpenTests`, `ReservationCreateTests`; UT `MovementRulesTests`.

## A2 + B5: the paging check

- **Principle:** one rule in several places.
- **Places** (`skip < 0`: "Atlanacak satır sayısı eksi olamaz."; `take` outside 1..MaxTake: "Bir sayfada 1 ile {MaxTake} arası satır istenebilir."): `Operations/CustomerOrderService.Read.cs:34` (B: `~32-40`), `Operations/CustomerOrderService.Outgoing.cs:21` (`~19-27`), `Operations/DeliveryNoteService.cs:45` (`~43-51`), `Picking/PickListService.Read.cs:105` (`~103-111`), `Distribution/DistributionListService.Read.cs:24` (`~22-30`), `Counts/CountRoundService.Read.cs:27` (`25-33`), `Counts/CountService.Missing.cs:30` (`28-36`), `Counts/CountService.Read.cs:35` (`33-41`), `Counts/CountService.Report.cs:19` (`17-25`), `Counts/CountService.Tasks.cs:19` (`17-25`), `Putaway/PutawayService.Read.cs:160` (`158-166`), `Receiving/ReceiptService.Read.cs:82` (`81-84`, already `CheckPage`), `Replenishment/ReplenishmentService.Levels.cs:30` (`28-35`), `Transfers/TransferService.Outgoing.cs:22` (`20-28`), `Transfers/TransferService.Read.cs:46` (`44-52`); `Stock/StockReadEndpoints.cs:41` (`~39-47`, 200/500, through `ApiProblems.Validation`).
- **Not in this module, leave:** `src/Modules/Reporting/Otomasyon.Modules.Reporting/ReportQuery.cs:76-82` (it throws).
- **Harm:** a forgotten check lets `take=100000` through.
- **Change:** `CheckPage(int? skip, int? take, int maxTake)` returning `OperationProblem?`, called **at the place where each check stands now**, because order decides which message is shown. **`StockReadEndpoints` stays as it is.** `InventoryExport.ServicePage = 200` must stay within every `MaxTake`.
- **Tests:** IT `CountReadTests`, `CountRoundTests`, `CountTaskTests`, `MissingReportTests`, `DeliveryNoteTests`, `MinMaxReportTests`, `PutawayReadTests`, `TransferDocumentTests`, plus the new ones above.

## Comments

- 2026-12-31: Done: Operations/FormRules.cs; ids pinned in FormIdTests, paging refusals in ListPagingTests.
