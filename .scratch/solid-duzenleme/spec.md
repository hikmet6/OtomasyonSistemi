# SOLID tidy-up

## Goal

Follow SOLID as far as is sensible. Behaviour does not change.

The source is a read-only survey at `ae8e5f2` in five reports: A (Inventory: stock, orders, picking), B (Inventory flows), C (Catalog and BuildingBlocks), D (host, small modules, tests), E (Web). No build or test was run in it, so its claims are proposals from reading: check each one in the code. Where a proposal would change behaviour or is not worth it, leave it out and say so.

The areas are in good shape. Most findings are one rule written in several places. Line numbers are from `ae8e5f2`.

## Rules that must hold

- Behaviour, API routes, JSON shapes, schema, migrations, permissions, SQL error numbers, Turkish texts, printed and exported output, order of validation checks and generated SQL stay identical.
- Bug fixes are not part of this work. They are in issue 10. A bug found on the way is reported, not fixed.
- No interface with one implementation, no extra layers. Comments explain why, in the style of the file; doc comments move with their members.
- One concern per commit. The solution builds with 0 warnings after each. Affected tests run before each commit (`dotnet test --project <path> --filter-class "*Name"`).
- Where an issue says "tests first", the characterisation tests are committed green on the unchanged code before the refactoring.
- Tests are not weakened, deleted or loosened. A change because a name moved is fine and is reported. The one decided removal is the asserts of the dead `CountRules` methods (issue 05).
- The development database is not touched and applied migrations are not edited.
- ADR 0001 (module boundaries) and the stored form-key identities (ADR 0009, 0010, 0023) hold.
- Web: there is no bUnit. `ComponentRenderer` finds page types, component types, parameter names and button texts, so those stay. `UnreadNumberTests` reads the Razor source: a write moved out of a `.razor` file escapes the guard with green tests, so only reads and pure rules move.

## Ranked work

Finding ids carry the report letter. Possible bugs are `X-bug-N`.

| Order | Issue | Findings | Principle | Benefit | Risk |
|---|---|---|---|---|---|
| 1 | 01 Rules shared by modules | D-1 = C1, D-2 = C4, D-4 | one rule, one place | H | L |
| 2 | 02 Host, Reporting, guards | D-5 a+b, D-6, D-3 | guard tests, duplicated rule | M | L (D-3: M) |
| 3 | 03 Catalog | C2, C3 + C9, C7, C6, C5, C10, A7 (Catalog half) | DIP, SRP, duplicated rule | M | L (C5: M) |
| 4 | 04 Inventory form rules | A1 + B4, A2 + B5 | one rule, one place | M | L |
| 5 | 05 Inventory directions and copies | A3, B3, A6, A7, A8, A9, B9, B10 | dependency direction, SRP, duplicated rule | M | L |
| 6 | 06 Inventory workflows | A5, B1 (transfer half), B7, B8, B6 | SRP, duplicated rule | M | M |
| 7 | 07 UI rules | E-3, E-5, E-6, E-7, E-8, A6 (UI part) | SRP, OCP, duplicated rule | M | L-M |
| 8 | 08 UI live lists | E-1 | SRP, duplicated rule | H | M |
| 9 | 09 After go-live | A10, C8, A4 = B2, E-4 | SRP, duplicated helper | M | M-H |
| - | 10 Possible bugs (owner decides) | all `X-bug-N` | not refactoring | - | - |

Issue 09 waits because it touches the central write paths, the benefit is M against a risk of M-H, and nothing in daily use is worse without it.

## Left alone on purpose

### Not done by decision

- D-7 (400/403/409 answers and signal publisher per module): small benefit, and Infrastructure would get an ASP.NET dependency.

### Not in any group of the decisions

- A, dead `SalePriceRules.HasPrice` (`:80`) and `Overwrites` (`:84`), called by `SalePriceRulesTests` only: the decisions remove dead `CountRules` methods only.
- E-2 and E-9: applying them corrects E-bug-1 and E-bug-6, so they travel with issue 10.
- B-bug-1 half of B1 (count status words): it changes a printed text, so it is in issue 10.

### Report A

- `StockPosting` (7 partial files): one job, the only writer of the ledger (ADR 0007).
- `PickListService` as a whole: long but cohesive; `PickSources` already knows the document kinds.
- `MovementRules`, `OperationRules.All`: one exhaustive table or switch per rule.
- Ids from form keys (`IdFor` hashes): report A would leave the nine copies; the decisions overrule this and issue 04 shares `IdOf`.
- `BatchFingerprint.NormalizeCurrency` against `CurrencyRules.Normalize`: the first feeds a stored hash and must not follow the second.
- `RequestHash` / `OrderRequestHash`: stored hashes of two formats.
- `CodeFor` per document: one line each with its own prefix.
- `SalePriceService` against `CostService`: similar flow, different rules (ADR 0015, 0018).
- `OpeningStockImportTemplate`: its rules are already in `OpeningStockRules`.
- `PurchaseStock` with its own context on the caller's transaction: the contract's purpose (ADR 0025).
- `LiveFilters` reading `IValueHttpResult`: a filter has nothing else to read, and it tests the type.
- `IBinUsage`, `IPostingProbe`: single implementations but real seams.
- `InventoryDbContext` constants and older features registered in `InventoryModule` / `InventoryExportSources`: tidiness only.
- `SearchNames.DocumentText` against `MovementTexts.DocumentKindName`: they differ and shown texts must stay.

### Report B

- `CountService.Close.cs`: one subject; lock order is easier to check in one place (ADR 0010, 0023).
- `NotificationKind` handling in scope, reader, texts and pending rows: EF expressions, a rule table would not translate.
- `ReceiptService`, `PutawayService`, `PutBacks`: long but cohesive partials.
- `RetentionBatches`: already shared; the two jobs differ in statement and limits.
- `HeldShelves`, `ReplenishmentRules`, `ReceiptSplit`, `CountDifference`, `CountReviewStamp`: already single, pure places.
- `CountStatus.Counting || PendingApproval` in 9 queries: `CountRules.IsOpen` does not translate to SQL.
- Unpicked goods in SQL (`TransferService.Work.cs`) and in C# (`TransferRules.Unpicked`): same reason.
- "The caller may see this location" in 16 lists: two lines each with their own message.
- Trim-and-length checks of notes and reasons (about 20): field, limit, noun and texts differ.
- `NotificationReader` clamping `take`: deliberate and tested.
- Outcome records beside `(Value, Problem)` tuples: style.
- A receipt or count start repeated under its key compares only location or shelf, a transfer the whole form: documented; a question for the owner, not a refactoring.
- Interfaces for these services: one implementation each, tests go through HTTP.

### Report C

- Equivalents computed in SQL and in memory: the answers differ today (C-bug-1, C-bug-2), so merging changes behaviour.
- Text filter in SQL and in memory: one must translate to SQL; `SearchParityTests` guards the pair.
- `SearchEngine.cs`: long but one subject, well covered.
- `DesignationParser`, `QueryReader`, `AffixSegmenter`, `BeltCodeParser`: pure and tested; their helpers differ in rules.
- Belt parse result switches: each gives a different output from one result type.
- `IImportTemplate` with many members: the optional ones have defaults.
- `IProductCatalog` (11 methods): one small implementation; splitting only adds registrations.
- `ICatalogChangeFeed` / `ICatalogChangeSubscriber`, `IStockUsage` / `NoStockUsage`: real seams.
- `ImportEngine`, `ExportEngine`, `SnapshotReads`, `SearchIndexData`: one responsibility each.
- Category tree walks: a few lines each with different questions.
- Name checks of unit, brand and category: simple; the Excel text differs on purpose.
- `EquivalenceDefaultFiles` strict parser and `CatalogModule` registration: cohesive.

### Report D

- Module registration in 7 modules: four plain lines each, with differences a helper would hide.
- `LiveAudience` topic-to-permission switch: one place; unknown topics go to nobody by design.
- `LiveBroadcaster`, `JobEngine`, `SaleQueries`, `PurchaseQueries`, `StockStatusQueries`, `PartyImportTemplate`: long but one job each.
- The report text rule in four forms: sharing an expression costs more than it saves once D-1 is done.
- Lenient against strict version checks: ADR 0028; `RowVersions.IsStale` is already shared.
- `AccessEdits` row locks against row versions: ADR 0028; already one helper.
- Idempotency keys across modules: only Inventory has them.
- Permission one-liner and user-id parsing in endpoints: one framework call each.
- `IImportPermissions` used by Reporting: a naming matter only.
- "Bu lokasyonun stoğuna erişiminiz yok." (3 places) and the "TRY" default (2): constants, no logic.
- `AdminCommand` and device approval written apart from the endpoint: recovery rules differ on purpose.
- `Program.cs` module list, `IExportSource` property lists, `BranchDirectory` with two interfaces: fine as they are.
- No `Access` signal on a new location: ADR 0014 bounds the staleness.
- The 1205 walk in `StockPosting.cs:205`: one place.

### Report E

- `PickListDetailPage`: one state machine; rules in `PickingScreen`; well tested.
- `OrderDetailPage`, `ReplenishmentPage`, `ProductSearchPage`, `OutgoingPage`, `BinsPage`: cohesive, rules already extracted.
- `MovementHistoryPage`, `StockStatusPage`: their two list modes do not fit E-1.
- Similar `SendAsync` in the order dialogs: different error handling, and `UnreadNumberTests` expects the writes there.
- Wide clients (`ICatalogClient`, `IInventoryClient`, `IStockOperationsClient`, `IOrdersClient`, `ICountsClient`, `IReceiptsClient`): one HTTP implementation each, faked with `DispatchProxy`.
- `ApiHttp` repeated try/catch: one file, tested.
- Two idempotency styles: different rules on purpose.
- Enum-to-Turkish switches: each text has one home.
- Putaway's own print block, "TL" against "TRY": output must stay identical.
- The replay suffix "(bu işlem daha önce kaydedilmişti)": a fixed text, not a rule.
- Interface, records and texts in one client file: file organisation only.
- The ten list pages with the E-1 skeleton but real differences (CountsPage, OrdersPage, ReceiptsPage, PickListsPage, PutawayListsPage, MovementHistoryPage, StockStatusPage, BinContentsReportPage, JobHistory, NotificationsPage).

## ADR conflicts

None.
