# 02 - Host, Reporting and guard tests

Status: resolved

See `../spec.md` for the rules that must hold. `~X` = `src/Modules/X/Otomasyon.Modules.X/`.

## D-5: two cheap architecture rules are missing

- **Principle:** guard tests for ADR 0001, worth having before the refactoring.
- **(a) Places:** `tests/Otomasyon.ArchitectureTests/SolutionLayout.cs:24-25` lists modules by hand and `ModuleStructureTests` checks that list only. A new folder under `src/Modules` without a Contracts project passes. **Change:** assert that the folders under `src/Modules` equal `SolutionLayout.Modules` (as `Every_module_schema_is_on_the_scans_list` does for schemas).
- **(b) Places:** `tests/Otomasyon.ArchitectureTests/ReportingBoundaryTests.cs:18-29` and the scans after it guard only the reporting schema and Reporting's reads. Nothing stops Inventory from reading `[catalog].[Products]` in SQL. **Change:** assert that no module except Reporting names another module's schema. Match the SQL form only (`[schema].`, or `FROM|JOIN|UPDATE|INTO schema.`), or C# such as `catalog.FindManyAsync` gives false alarms. No violation today, so it starts green.
- **Tests:** these are the change.

## D-6: the Excel import and its error report repeat the preparation

- **Principle:** duplicated rule.
- **Places:** `src/Host/Otomasyon.Api/Excel/ExcelEndpoints.cs:185-219` (`ImportAsync`) and `:246-277` (`ErrorReportAsync`): find template, read file, read mode, build request, take the slot, run, turn `ImportParameterException` into 400.
- **Harm:** a limit or mode added to one only makes the error report describe another check than the import did.
- **Change:** private `RunAsync(..., bool commit, string? expectedHash, CancellationToken stopping, Func<IImportTemplate, ImportRun, IResult> answer)` in the same file; each endpoint keeps only its answer. Slot and file stay held until the answer is built. The error report passes no stopping token, as now.
- **Tests:** `ExcelEndpointTests`, `ExcelRobustnessTests`, `ExcelPermissionTests`.

## D-3: the movement filters are written once per record type

- **Principle:** duplicated rule.
- **Places:** `~Reporting/Movements/MovementQueries.cs:189-272` `HeadersAsync` and `:275-358` `LinesAsync`; `OfDocument` twice (`:365-375`, `:378-387`). Comments at `:221` (index seek, `:221-225`) and `:360-364` (literal kinds) matter. Same pattern: `~Reporting/Stock/StockStatusQueries.cs` `Pending` (`:321-354`) and `Balances` (`:363-396`).
- **Harm:** a filter added to one only makes Liste disagree with Ayrıntılı Liste, or Bekleyen with the stock rows, on screen and in Excel.
- **Change:** `internal interface IMovementFacts` (BranchId, ToBranchId, DocumentKind, DocumentId, CreatedBy, PartyId, Kind, CreatedAt) on both records and one private `Common<T>(IQueryable<T>, filter, scope) where T : class, IMovementFacts`. Card, bin, the two `OfDocument` and the index seek stay separate. Likewise `ICardStockRow` for the two stock records.
- **Condition:** compare `ToQueryString()` before and after. Do it only when the SQL is identical; otherwise drop D-3 and say so.
- **Tests:** `MovementHistoryTests.The_card_bin_document_user_party_and_kind_filters_keep_only_their_movements`, `MovementLineTests`, `MovementHistoryDayTests`, `ReportExportTests`, `StockStatusTests`, `ReportingViewsTests`; `ReportsBenchmark` for speed.

## Comments

- 2026-12-31: Done: 556615c, 241a5a7, 8da2b2a. D-3 taken: ToQueryString was identical for 15,488 filter combinations. ReportsBenchmark was not run.
