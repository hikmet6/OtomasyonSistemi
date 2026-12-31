# 01 - Rules shared by modules

Status: resolved

See `../spec.md` for the rules that must hold.

`CAT/` = `src/Modules/Catalog/Otomasyon.Modules.Catalog/`, `INF/` = `src/BuildingBlocks/Otomasyon.Infrastructure/`, `SK/` = `src/BuildingBlocks/Otomasyon.SharedKernel/`, `~X` = `src/Modules/X/Otomasyon.Modules.X/`, `IT/` = `tests/Otomasyon.IntegrationTests/`.

## D-1 = C1: card-code normalization is copied by hand

- **Principle:** one rule in several places.
- **Places:** original `CAT/CodeNormalizer.cs:13-46` (`Normalize`, `Upper(char)`). Copy `~Reporting/ReportQuery.cs:147-177` `ReportRules.NormalizeCode` (its comment at :149 says to change it with the original), used by `~Reporting/Stock/StockStatusQueries.cs:340, 382`, `Sales/SaleQueries.cs:181`, `Purchasing/PurchaseQueries.cs:265`. Letter rule again at `INF/Excel/ExcelValue.cs:137-138`. Whole-string upper form at `CAT/ProductCatalog.cs:47, 144`, `CAT/Search/IdentifierKeys.cs:12`, `CAT/Equivalence/AffixRules.cs:25`, `CAT/Equivalence/EquivalenceDictionary.cs:202` (this one does not trim). The copies give the same result today; the original also accepts null.
- **Harm:** a change to the original (for example dropping `_`) stores cards in the new form while report filters compare with the old one. Reports silently miss cards.
- **Change:** move `CodeNormalizer` unchanged to `SK/CodeNormalizer.cs`, public static, with `Normalize`, `Upper(char)` and `UpperTrimmed(string?)`. Delete `NormalizeCode`; `ExcelValue.Upper` delegates. Keep `EquivalenceDictionary.Upper` untrimmed. Leave `SearchText.Fold`. Leave every `ToUpperInvariant` that does not fold ı/İ: that is a bug (issue 10, C-bug-5).
- **Tests:** `CodeNormalizerTests`, `ExcelValueTests` (Upper, line 125), `IdentifierKeysTests`, `StockStatusTests`, `SalesReportTests`, `PurchaseSuggestionTests`, `IT/ReportExportTests`, `IT/OtherReportsTests`. No test compares the copies.

## D-2 = C4: SQL Server error numbers are recognised by hand

- **Principle:** one rule in several places.
- **Places (2601/2627):** `CAT/DefinitionEndpoints.cs:39`, `CAT/Writing/WriteResult.cs:73`, `CAT/Equivalence/EquivalenceDefaultsLoader.cs:134`, `CAT/Persistence/CatalogDbContext.cs:125`; `~Inventory/ApiProblems.cs:29`, `Notifications/NotificationReader.cs:156`, `Orders/AllocationStore.cs:77`, `Picking/PickListService.Read.cs:490`, `Stock/StockPosting.cs:214`; `~Jobs/JobEndpoints.cs:83`, `JobEngine.cs:167`; `~Organization/BranchEndpoints.cs:102`; `INF/Persistence/SearchKeyBackfill.cs:64`.
- **Places (547):** `CAT/DefinitionEndpoints.cs:52` (by constraint), `~Inventory/BinWriter.cs:307` (any constraint).
- **Twin methods:** `ApiProblems.SaveUniqueAsync` (`CAT/DefinitionEndpoints.cs:31-46`) and `WriterSaves.SaveUniqueAsync` (`CAT/Writing/WriteResult.cs:64-79`), identical but for the return type.
- **Harm:** whether the index is named differs from place to place; a change to matching in one Catalog copy makes cards and definitions answer the same clash differently.
- **Change:** new `INF/Persistence/SqlErrors.cs`: `IsUniqueViolation(SqlException)`, `IsUniqueViolation(DbUpdateException, string? index = null)`, `IsForeignKeyViolation(DbUpdateException, string? constraint = null)`. Use it in all places above, Inventory included, replacing **only the predicate**: same exception type, named or not named, same `attempt <` conditions. `ApiProblems.SaveUniqueAsync` calls `WriterSaves.SaveUniqueAsync` and returns `?.ToHttp()`. Leave the 1205 walk at `StockPosting.cs:205`.
- **Tests:** `CatalogDefinitionTests`, `BranchTests`, `BinTests`, `JobEndpointTests`, `JobEngineTests`, `StockIdempotencyTests`, `AllocationConcurrencyTests`, `NotificationReadTests`, `TurkishSearchTests`, `ProductWriterTests` (`Simultaneous_first_cards_of_a_new_base_code_share_one_base_code`), `EquivalenceTableTests`. Race branches are only partly reached.

## D-4: the Istanbul day start and the allowed report dates exist twice

- **Principle:** one rule in several places.
- **Places:** `~Reporting/ReportQuery.cs:128-144` (`BackwardsMessage`, `DateRangeMessage`, `FirstDay`, `LastDay`, `StartOf`) and `~Inventory/Operations/IstanbulDate.cs:9-38` (same values, texts and method; comment at :8 says it must match Reporting). Same conversion for any time: `~Jobs/ScheduleCalculator.cs:34-38`.
- **Harm:** the day border decides which movements are in a report, and nothing enforces that the two agree.
- **Change:** add `StartOf(DateOnly)` and `At(DateOnly, TimeOnly)` to `SK/IstanbulTime.cs`; all three call them (Jobs keeps `.ToUniversalTime()`). New `SK/ReportDays.cs` with first and last day and the two texts. `CheckRange` stays in Inventory.
- **Tests:** `MovementHistoryDayTests`, `CountDifferenceReportTests`, `ReceiptReportTests`, `JobScheduleCalculatorTests`.

## Comments

- 2026-12-31: Done: 6dfbdd7, a3d1d42, 3f2c780.
