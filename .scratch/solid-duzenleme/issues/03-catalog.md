# 03 - Catalog

Status: resolved

See `../spec.md` for the rules that must hold. `CAT/` = `src/Modules/Catalog/Otomasyon.Modules.Catalog/`, `INF/` = `src/BuildingBlocks/Otomasyon.Infrastructure/`, `IT/` = `tests/Otomasyon.IntegrationTests/`.

Order: C2, C3 with C9, C7, C6, C5, C10.

## C2: the Min/Maks template has its own card lookup

- **Principle:** one rule in several places.
- **Places:** `CAT/Excel/EquivalenceExceptionImportTemplates.cs:13-71` (`ExcelCards`) and `CAT/Excel/MinMaxImportTemplate.cs:125-162`. The İç kod query alone is repeated in the group template (same file as `ExcelCards`, `:296-305`) and `CAT/Excel/ProductImportTemplate.cs:375-385`. Differences: Min/Maks "not found" for Tam kod ends with "(min/maks yalnız var olan karta yazılır)" and Min/Maks does not chunk its codes by 1000.
- **Harm:** a change in how a file names a card is made in one template only.
- **Change:** move `ExcelCards` to `CAT/Excel/ExcelCards.cs`; give `Find` an optional `string notFoundNote = ""`, placed before the final full stop; use it in `MinMaxImportTemplate.PlanAsync`. Leave the other two (they need other card columns). The message stays byte-identical.
- **Tests:** tests first, assert the full Tam kod error text. `IT/ExcelMinMaxImportTests` (`Bad_rows_are_reported_and_nothing_is_written` checks the column only), `IT/ExcelEquivalenceExceptionImportTests`.

## C3: exports build import templates with `null!` dependencies

- **Principle:** DIP.
- **Places:** `CAT/Excel/CatalogExportSources.cs:103, 174, 292, 319, 337, 359, 386`. Good pattern: static `AllColumns` at `CAT/Excel/ProductImportTemplate.cs:39` and `CAT/Belts/BeltProfileImportTemplate.cs:33`. Also `EquivalenceImport.SaveAsync(db, null!, [], ...)` at `EquivalenceImportTemplates.cs:361` and `EquivalenceExceptionImportTemplates.cs:221`.
- **Harm:** a template that starts using a dependency while building columns compiles, imports work, and only the export fails at run time.
- **Change:** `MinMax`, `Affix`, `ClassRelation`, `BaseCodeAlias`, `EquivalenceOverride` and `EquivalenceGroup` templates get `public static readonly IReadOnlyList<ExcelColumn> AllColumns`, with `Columns => AllColumns`. `BaseCodeImportTemplate` gets static `ColumnsFor(Category? category)`, used by `ColumnsAsync` and the export. Split `EquivalenceImport.SaveAsync` into an overload without versions for those two callers. A bad or missing `categoryId` gives the same answer as now (base columns only).
- **Tests:** `IT/ExcelExportTests` (`Every_list_exports_with_both_permissions_and_neither_alone_is_enough`), `IT/ExcelRoundTripTests`, `IT/ImportTemplateColumnTests`.

## C9: attribute columns repeated, error column found in the message text

- **Principle:** one rule in several places; hidden coupling to a text.
- **Places:** which attributes are columns: `CAT/Excel/BaseCodeImportTemplate.cs:183-184` and `CAT/Excel/CatalogExportSources.cs:182`. Header "Ad (birim)": `BaseCodeImportTemplate.HeaderOf` (`:62`) and `CategoryExportSource`, `CatalogExportSources.cs:214`. `BaseCodeImportTemplate.ColumnOf` (`:177-181`) looks for `"<attribute name>"` in the message made at `CAT/Writing/BaseCodeWriter.cs:179, 186, 197`.
- **Harm:** rewording the message puts every bad size under "Ana kod"; different ordering makes exported sizes import into the wrong column.
- **Change:** make `AttributesOf` internal and use it and `HeaderOf` from the export. Give `WriteError` an optional `Guid? AttributeId`, not sent over HTTP, set at the three places; `ColumnOf` uses it.
- **Tests:** `IT/ExcelBaseCodeImportTests` (`The_template_carries_the_category_attributes_and_needs_a_category`, `New_codes_are_added_with_their_values_and_bad_rows_stop_the_file` checks column "İç çap (mm)"), `IT/BaseCodeTests`.

## C7: base-code rule checks sit in the endpoint, the note rule twice

- **Principle:** SRP, one rule twice.
- **Places:** `CAT/Equivalence/EquivalenceTableEndpoints.cs:353-388` (`ApplyRuleAsync`), `:390-397` (`Note`); `CAT/Equivalence/EquivalenceTableRules.cs:100-105` (`Note`). `Relation` and `Alias` are already pure there.
- **Harm:** testable only through HTTP; another writer of rules would copy them.
- **Change:** add `EquivalenceTableRules.Rule(SaveBaseCodeRuleRequest)` returning `(From, To, Note, Field, Message)` as `Alias` does; the endpoint keeps the category lookup and copying onto the entity; delete its `Note`. Keep the order of checks: category, from, to, digits, note.
- **Tests:** `IT/EquivalenceTableTests` (`A_rule_maps_whole_codes_only_and_needs_matching_digits`), `BaseCodeResolverTests`.

## C6: the belt profile endpoint file holds rules, pairs, defaults loader and data

- **Principle:** SRP; the writer depends on the endpoint class.
- **Places:** `CAT/Belts/BeltProfileEndpoints.cs:16-36` (`BeltProfileRules`), `:167-226` (load defaults), `:228-231` (`Other`, `Ordered`), `:251-296` (`StandardBeltProfiles`); used from `BeltProfileWriter.cs:132-135` and `BeltProfileImportTemplate.cs:199`. `Ordered` copy: `CAT/Equivalence/EquivalenceExceptionRules.cs:14`. `Other` inline at `CAT/Excel/CatalogExportSources.cs:275`. "Classic or narrow profile with this top width" in `CAT/Belts/BeltSearch.cs` (`FindAsync`) and `CAT/Search/SearchEngine.cs:702`.
- **Harm:** `Ordered` must match a database check constraint; "simplifying" one copy to `Guid.CompareTo` breaks saving pairs for about half the ids.
- **Change:** move without editing: `BeltProfileRules` to `Belts/BeltProfileRules.cs` (plus `HasTopWidth(BeltProfileInfo, decimal)` for both size searches, and `Other`); `StandardBeltProfiles` to `Belts/StandardBeltProfiles.cs`; body of `LoadDefaultsAsync` to `Belts/BeltProfileDefaultsLoader.cs`; `Ordered` to `Persistence/SqlGuidOrder.cs`, one copy. The loader keeps raising versions when profiles are added and publishes only when just pairs are added.
- **Tests:** `IT/BeltProfileTests`, `IT/BeltProfileRefreshTests`, `IT/BeltRaceTests`, `IT/ExcelBeltProfileImportTests`, `IT/SearchBeltTests`, `BeltSearchTests`.

## C5: group membership is written by the endpoint and by the Excel template

- **Principle:** one rule in several places; a template depends on an endpoint class.
- **Places:** `CAT/Equivalence/EquivalenceExceptionEndpoints.cs:244-246` (row lock), `:253-307` (`SetMembersAsync`); `CAT/Excel/EquivalenceExceptionImportTemplates.cs:387-390` (limit), `:408` (calls the endpoint class for the lock), `:417-437` (join). `MayJoin`, `Automatic`, `Elsewhere` are shared in `EquivalenceExceptionRules`. The endpoint checks the limit under the lock, the template before it. Endpoint replaces the list, Excel only adds (intended).
- **Harm:** the guard "take the card only if it is in no group or already in this one" is a concurrency rule; changing one copy lets an import steal a card.
- **Change:** new `CAT/Equivalence/EquivalenceGroupMembers.cs` (internal static): `HoldAsync(db, id)`, `JoinAsync(db, id, cardIds)` returning whether every card joined (chunks of 1000), `LimitMessage`. Both callers use it; lock order (groups first, sorted by id) stays with callers. **The limit check stays where it is.**
- **Tests:** `IT/EquivalenceGroupTests` (`Members_changed_since_the_window_was_opened_refuse_the_save`, `Of_members_saved_at_the_same_moment_one_save_stands`), `IT/ExcelEquivalenceExceptionImportTests` (`Groups_open_at_their_first_row_and_members_are_only_added`). No test races an import against a screen save.

## C10: ExcelSheetReader is also the upload safety guard

- **Principle:** SRP.
- **Places:** `INF/Excel/ExcelSheetReader.cs:473-735` (`Inspect`, `IsXml`, `Scan`, `ContentTypes`, `CountingStream`, `UnpackedTooLargeException`) against `:125-472`.
- **Harm:** modest: header matching is reviewed in the same file as zip-bomb limits.
- **Change:** move the block to `INF/Excel/ExcelPackageGuard.cs` (internal static, entry `Inspect(Stream, List<string> warnings)`). Public constants stay on `ExcelSheetReader`.
- **Tests:** `ExcelSheetReaderTests`, `IT/ExcelRobustnessTests`, architecture `ExcelPackageTests`.

### A7 (Catalog half)

Added by the controller: `Excel/CatalogExportSources.cs:27` casts an endpoint's `IResult` to read its value (used at `:206, :233, :251`), so a changed answer fails only when someone exports. Each endpoint class gets a `ReadAsync` with today's body, `ListAsync` answers with it, the export calls it, the cast goes. Tests: `ExcelExportTests`.

## Comments

- 2026-12-31: Done: fd83f92 to b701670, and 3b1d161 (the party export had the same null! template). SQL differs in three places with the same answers: the Min/Maks İç kod lookup reads two columns, the base-code export reads its category once per step, an empty member list sends no UPDATE.
