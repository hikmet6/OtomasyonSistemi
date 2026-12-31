# 08 - UI live lists

Status: resolved

See `../spec.md` for the rules that must hold, the web test constraints included. Paths are relative to `src/Web/Otomasyon.Web.Ui`.

## E-1: the live, paged list is written out on every list page

- **Principle:** SRP, duplicated rule.
- **Places** (`LoadAsync`, `ReloadSilentlyAsync`, `ReadAgainIfAsked`, `MoreAsync`, and `generation, loading, listChanged, reload, items, total, error`). Line numbers in that order:

| Page | Load | Silent reload | ReadAgain | More | Extra |
|---|---|---|---|---|---|
| `Pages/Counts/CountDifferencesPage.razor` | 172 | 201 | 227 | 237 | |
| `Pages/Counts/MissingPage.razor` | 202 | 227 | 253 | 263 | |
| `Pages/Deliveries/DeliveryNotesPage.razor` | 176 | 199 | 225 | 233 | |
| `Pages/Deliveries/DistributionListsPage.razor` | 139 | 162 | 188 | 196 | |
| `Pages/Receiving/DiscrepanciesPage.razor` | 194 | 217 | 243 | 251 | |
| `Pages/Transfers/OutgoingTransfers.razor` | 156 | 176 | 202 | 210 | |
| `Pages/Transfers/TransfersPage.razor` | 213 | 236 | 262 | 270 | |
| `Pages/Stock/MinMaxPage.razor` | 155 | 174 | 199 | 207 | `Show` (148): below/above counts |
| `Pages/Deliveries/OutgoingPage.razor` | 425 | 448 | 474 | 482 | `Show` (415): drops chosen orders |

- **Harm:** this is a concurrency protocol (overtaken reads, a signal during a load, the "Liste değişti" bar) that came out of several reviews (17 I-1, K12). The next correction must be made in 19 files. The copies have drifted: after a successful "Daha fazla" some clear the old error (Discrepancies, BinContents, Movement, StockStatus), the others keep it.
- **Change:** `Live/LivePagedList.cs`, `sealed class LivePagedList<T>`: constructor takes page size, `Func<int, Task<ApiResult<TPage>>>` (or a delegate returning items and total), optional `Action<TPage>` "page taken" (MinMax, Outgoing), and the page's `StateHasChanged`. It owns `Items, Total, Loading, Error, Changed` and `LoadAsync`, `MoreAsync`, `ReloadSilentlyAsync` over the existing `LiveListReload`. Pages keep filters, `Query(skip)`, markup and texts.
- **Decided:** the **nine pages above only, one commit each**. The "old error after Daha fazla" difference is kept by a constructor flag, not unified.
- **Tests first:** screen tests for `DeliveryNotesPage` and `DiscrepanciesPage` (none today). Pure tests for the new class: overtaken load, signal during load, bar past page one, failed quiet read.
- **Existing tests:** `LiveListReloadTests`, `CountAreaScreenTests`, `MissingReportTests`, `DistributionListScreenTests`, `DeliveryScreenTests`, `LeftPageTests`, `PutBackScreenTests`, `TransferScreenTests`, `OrderFetchScreenTests`, `ReplenishmentScreenTests`, `UnreadNumberTests`.

## Comments

- 2026-12-31: Done: LivePagedList on all nine pages (OutgoingPage in ddc1ce8, where the page may set Error because "Teslim et" shows its fault on the same line).
