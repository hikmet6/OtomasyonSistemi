# Spike: one web view per tab in a WPF frame

Measurements of issue 03, run on 2027-01-01 with a throwaway program outside the repository. File names such as `Host.cs`, `shots/` and `logs/` mean that program; it was not kept. What was decided
from it stands in ADR 0036 (tabs, live connection) and ADR 0037 (printing); where they differ, they count.
"Stock" = `BlazorWebView` 10.0.130 (uses `WebView2CompositionControl`). "Own host" = a small class of mine on the public
`Microsoft.AspNetCore.Components.WebView.WebViewManager` with the classic HWND control `Microsoft.Web.WebView2.Wpf.WebView2`
(`SpikeTabs/Host.cs`, class `HwndHost2`, about 80 dense lines, I expect 200 in normal formatting).

## 1. Verdict

**The model "one web view per tab" holds.** Every tab has its own DI scope, `NavigationManager`, `NavigationLock`, query string,
title and renderer process. Ten tabs are affordable, 50 open/close cycles leak nothing, a crash stays in its tab.

**The stock control is the weak part, not the model.** Side by side, same pages, same tests:

| | Stock `BlazorWebView` | Own host (HWND) |
|---|---|---|
| Stale picture 0.7 s after a switch or change | 9 of 3599, newest SDK 3 of 600 | 0 of 1200 |
| Right picture after a switch, 8 tabs, median / max | 48 to 67 ms / 101 ms | 30 ms / 48 ms |
| New tab keeps the older picture when the page changes right after its first paint | 1 of 184, under extra load 5 of 36 | 0 of 160, 0 of 32 |
| Resize, looked at 16 ms after each of 600 steps | 78 old size, 2 blank | 600 right |
| New tab to pixels (from the 2nd tab on) | 152 to 316 ms | 103 to 185 ms |
| Commit per extra tab (app + WebView2) | about 66 MB | about 35 MB |
| 10 tabs: commit / private working set | 973 / 531 MB | 646 / 375 MB |
| Tab closed 100 ms after opening, 20 times | 2 web views and renderers leaked | 0 |
| In-app `target=_blank`, Ctrl+click, `window.open` | built-in handler starts the external browser; needs reflection or a script | no such handler, our own event decides |
| Text of an unhandled exception | only through a page script | arrives in `SendMessage`, can be logged there |
| WPF drawn over the page (overlay, opacity, clipping) | possible | not possible, only `Popup` and windows are above it |
| Closing a tab that is suspended, broken or whose process is gone | hangs; can be cured from outside, with one private field | hangs as well, cured inside the class |
| WPF renders in software (`ProcessRenderMode = SoftwareOnly`, the usual cure for a bad graphics driver) | **blank for good**, 10 of 10 looks | fine |
| Tab opened in the background with `Collapsed` (Ctrl+click) | does not start until it is shown | loads and renders, hidden from the start |
| Code to own | about 20 lines for closing and links | about 200 lines, built on public API |

Recommendation: the own host, unless the design needs WPF elements drawn over the page. Put both behind one interface
(`IBlazorHost` in `Host.cs`: `Element`, `Core`, `Ready`, `TryDispatchAsync`, `DisposeAsync`); changing over later is then one line.

**Pinning the old package 9.0.120 instead** (it still uses the HWND control) was tried briefly: it compiles and runs on .NET 10 with the same code. Against it:
it is out of support (as far as I know since 2026), every close throws `InvalidOperationException` (the package disposes the control on the wrong thread; 26 of 26; renderers and services
go away, but the window handles of the app grew from 27 to 60), and unhandled component errors arrive at `Application.DispatcherUnhandledException`, so they end the app unless handled. The own host is
the same control without these.

## 2. Machine and limits

- A new, fast desktop computer (24 threads, 64 GB, separate graphics card), one 1920x1080 screen at 100 %, Windows 11 Pro. **Much faster than an
  office PC: read the times as ratios, not as promises.**
- .NET 10.0.16, WebView2 runtime 159.0.4402.78. `WebView.Wpf` 10.0.130 brings WebView2 SDK 1.0.4314.35; the newest 1.0.4443.33 also works.
- NuGet warns (NU1903): `Microsoft.Extensions.Validation` 10.0.1, pulled in by the packages, has advisory GHSA-rqwp-67g9-2w53.
- Pictures are checked by pixels: every page paints a colour strip with its tab number and a counter, read back with
  `PrintWindow(..., 3)`; it equals the real screen, `RenderTargetBitmap` and `CapturePreviewAsync`.
- **While the session is locked, the screen saver runs or a full-screen Direct3D program is open, WPF presents nothing at all** (a plain
  .NET Framework WPF window did not even reach its first picture). Runs from such times are thrown away; later ones check for it. After the end of the
  screen saver both hosts were right at the first look, even a window that had been opened while it ran.
- Tests marked "off screen" ran with the window outside the visible area and at low priority, because the owner was using the PC.

## 3. Answers

### Q1 Memory, CPU, hiding

Window 1000x680, release build. Commit = private bytes. CPU = percent of ONE core over 20 s without input.

| Host, hiding | Tabs | Commit app + WebView2 | Private working set | Idle CPU | Open to pixels |
|---|---|---|---|---|---|
| stock, Collapsed | 1 | 170 + 206 = 377 MB | 168 MB | 0.86 | 938 ms (first) |
| stock, Collapsed | 5 | 293 + 329 = 623 MB | 309 MB | 0.94 (a first run: 12.0 once) | 761, then 199 to 316 ms |
| stock, Collapsed | 10 | 448 + 525 = 973 MB | 531 MB | 4.06 | 796, then 152 to 283 ms |
| stock, Hidden | 10 | 452 + 511 = 963 MB | 508 MB | 3.12 | 874, then 158 to 261 ms |
| stock, removed from tree | 10 | 444 + 511 = 956 MB | 505 MB | 1.56 to 3.90 | 953, then 194 to 269 ms |
| own, Collapsed | 1 | 114 + 217 = 332 MB | 159 MB | 0.86 | 651 ms (first) |
| own, Collapsed | 5 | 128 + 323 = 451 MB | 247 MB | 1.56 | 534, then 104 to 185 ms |
| own, Collapsed | 10 | 138 + 508 = 646 MB | 375 MB | 1.48 to 2.34 | 555, then 103 to 184 ms |

10 tabs are 15 `msedgewebview2` processes: 10 renderers plus 5 shared ones. Minimised, 5 tabs: 0.16 % (stock), 0.47 % (own host).

**Idle CPU of #39658 was not reproduced:** WPF in software and the browser without GPU: stock with one tab 1.4 %, minimised 4.1 %; own host with 5 tabs 1.2 %, minimised 0.5 %. With tier 0
forced as well, stock 1.4 and 0.6 %. The issue reports more than one whole core on a Remote Desktop server; a real remote session was not available here.

- **All three ways keep the state** (root component built once; text, counter and scroll position stay), and the page knows it is hidden:
  `visibilityState` is `hidden`, timers fall to one per second. CPU and memory do not differ beyond the noise. **Use `Collapsed`.**
- **Opening a tab in the background** (Ctrl+click) is where the hosts differ:
  - Stock with `Collapsed`: nothing starts, no `CoreWebView2`, no title, until the tab is shown; then 372 to 565 ms. `ApplyTemplate()` does not change that.
  - Stock with `Hidden`: starts and renders (222 to 253 ms), but the page believes it is visible (full timers) until it was shown once. Adding it visible and
    collapsing it after the first page works: loaded, and throttled.
  - Own host: loads and renders with `Collapsed` too, `hidden` from the start, title there; pixels 42 to 56 ms after showing it. While hidden there is no
    `requestAnimationFrame`, so "first painted" must not wait for one (add a time limit).
- `TrySuspendAsync` is safe for what is drawn and gives back resident memory only. Own host, 10 tabs, 9 suspended: private working set
  349 -> 229 MB, commit 610 -> 618 MB (no gain), idle CPU no gain. C# goes on rendering into a suspended tab; the newest state shows 45 ms
  after showing it, which also resumes it. Printing to PDF from it works.
  - **Trap:** a JS interop call into a suspended tab is not answered until the tab is shown. Every `await JS...` in a hidden tab stands still.
  - **Trap:** closing a suspended tab hangs, unless we answer its JS calls (Q3) or call `Resume()` first: 11 to 14 ms. (`Resume()` after the hang also frees it.)
  - On the shown tab it throws `InvalidOperationException` with a misleading text about a disposed control.
- `MemoryUsageTargetLevel = Low` on hidden tabs: private working set 381 -> 187 MB at once, 263 MB after 20 s, commit no gain, nothing stops
  working. If memory is an issue, use this one and leave suspending out.

### Q2 Switching, resizing, maximising

- 100 paced switches over 8 tabs, time to the right picture, median / p95 / max: stock Collapsed 67 / 96 / 101 ms, Hidden 48 / 82 / 101,
  removed 66 / 94 / 98 (one still wrong after 2 s); own host 30 / 37 / 48. Never the picture of another tab. No exceptions.
- 10 bursts of 100 switches without a pause: 0 wrong endings in all four.
- **Stale frames (dotnet/maui #35494) are real in the stock control.** 600 switches each; counted when the picture was still wrong after 0.7 s
  although the DOM was right:

  | | First round | Second round, screen checked |
  |---|---|---|
  | stock, Collapsed / Hidden / removed | 2 / 2 / 1 | 1 / 0 / 3 (of 599) |
  | stock, Collapsed, WebView2 SDK 1.0.4443.33 | | 3 |
  | stock, Collapsed, with a "nudge" | | 0 |
  | own host | 0 | 0 |

  None of the 12 healed by itself within 3 s, nor by `InvalidateVisual()`; a repaint of the page healed all of them. It happens with the window fully visible and also
  when a shown page changes, so a live stock update can stay invisible. The nudge (60 and 200 ms after showing, set an almost transparent
  `outline` on `<html>` for one frame) helps after a switch, but not for a change that comes later.
- Window covered by another one or minimised for 1.4 s while the page goes on changing, 12 rounds each, with and without a tab switch in between. Right again
  (median / max): stock 23 to 29 / 40 ms, own host 12 to 15 / 43 ms. The picture keeps up under the cover. Stock: 1 of 48 rounds stayed one change behind, the
  stale frame from above once more. Own host: 0 of 36.
- **WPF in software rendering** (`RenderOptions.ProcessRenderMode = SoftwareOnly`, checked in the window and on the real screen): the stock control never shows a page, not after a
  change, a tab switch or a resize. The browser has painted, but `D3DImage.IsFrontBufferAvailable` is false, and the control believes the hardware is there because
  `RenderCapability.Tier` still says 2. With the tier forced to 0 in my process, as in a remote session, the page appears. Own host: right within 90 ms in every
  combination of WPF software rendering and `--disable-gpu`.
- **A new tab that changes right after its first paint (spinner, then data).** A lost change means that the user goes on looking at the spinner until something else changes.

  | New tabs that kept the older picture (waited 2.5 to 5 s) | Stock | Own host |
  |---|---|---|
  | tabs opened one after the other, change after 0 or 20 ms | 1 of 160 | 0 of 160 |
  | first two tabs of a fresh program start | 0 of 24 | not run |
  | same, while the test also copied the real screen every 10 ms | 5 of 36 | 0 of 32 |

  So it is a matter of timing, and load on the compositor makes it much more frequent (`shots/softcheck-softcheck-again-2.png`: free window, counter 0 instead of 1).
  Whether a slow office PC behaves like the loaded case was not tested.
- Resize, 600 steps: stock showed the old size 78 times and nothing twice 16 ms after a step, and was right within 13 ms after the last step
  (#32812, small here). Own host right at all 600.
- Maximise and restore: right after 34 to 105 ms (stock), 22 to 76 ms (own host), no blank frame. A tab that was hidden while the window changed
  its size (30 times, between two sizes) was right 39 / 62 ms (stock) and 40 / 65 ms (own host; median / max) after showing it.

### Q3 Opening and closing 50 tabs

| 50 tabs, one after the other (off screen) | Stock | Own host |
|---|---|---|
| Commit before -> after 50 -> settled | 285 -> 473 -> 379 MB | 233 -> 335 -> 312 MB |
| From tab 10 to tab 50 | 442 -> 473 MB | 321 -> 335 MB |
| Renderers left, scopes left, hosts left | 1 (the open tab), 0, 0 | 1 (the open tab), 0, 0 |
| App handles before -> after | 910 -> 935 | 660 -> 681 |
| Close, median / max | 56 / 98 ms | 12 / 36 ms |
| Last tab closed | 0 WebView2 processes | 0 WebView2 processes |

No crash, no leaked process. Closing from a button inside the page, a second window with its own web view disposed while open
(#35496, which is about Server 2019), and `DisposeAsync` twice are all fine.

**Right order: remove from the visual tree, then `await DisposeAsync()` on the UI thread.**

- Without `DisposeAsync` everything stays: 20 tabs leave 20 renderers and 870 to 1400 MB more commit. WPF does not do it for you.
- Dispose first and remove later is harmless in the stock control; in the own host the WPF element stays referenced (small leak).
- From a thread-pool thread it throws `InvalidOperationException`.
- **Trap, stock only:** closing while the tab is still starting. Closed right after opening: fine. Closed 100 ms after opening: 2 of 20 logged
  `Unexpected exception in NavigateCore (ObjectDisposedException)` and left their renderer and web view behind. Hide the tab at once, but
  dispose only after `BlazorWebViewInitialized` and the first page. The own host checks a flag after every `await` and leaked none in 40.
- **Trap: `DisposeAsync` never returns when the page cannot answer** (waited 130 s). Blazor and the components call JS while they are disposed and wait for
  the answer: 9 calls on the page with Mud inputs, 1 on a plain one. Each hung tab keeps its renderer, its web view and its services.
  **Cure: from the moment of closing, answer these calls ourselves** (4.3). Four pages in each state, off screen:

| State of the tab | `DisposeAsync` alone, both hosts | Own host answers the calls | Stock, answered from outside |
|---|---|---|---|
| healthy | 11 to 44 ms | 10 to 42 ms | 11 to 45 ms |
| still loading | 11 to 51 ms | 11 to 16 ms | 12 to 54 ms |
| suspended | **hangs** | 9 to 17 ms | 6 to 10 ms |
| after an unhandled exception (`#blazor-error-ui`) | **hangs** | 9 to 22 ms | 15 to 17 ms |
| page in an endless JS loop | **hangs** | 10 to 17 ms | 12 to 17 ms |
| renderer process gone | **hangs** | 7 to 20 ms | 10 to 21 ms |
| browser process gone | **hangs** | 0 to 11 ms | 4 to 10 ms |
| left over at the end | 18 tabs with services, 10 renderers | nothing | nothing |

  Weaker ways: `Resume()` before closing a suspended tab works (11 to 14 ms), `Reload()` before closing a broken one too (37 to 114 ms more), but it must come
  BEFORE `DisposeAsync`, and nothing of this helps when the browser process is gone. A time limit for JS calls (`DefaultAsyncTimeout`) does not free the page with
  Mud inputs; it only covers calls made without a cancellation token of their own.
- Pages that behave badly while they are disposed, both hosts:

| Page | What happens |
|---|---|
| `DisposeAsync` awaits a JS call that never returns | hangs even on a healthy page; with the answers 13 ms |
| `DisposeAsync` of a component throws | tab closes normally (15 to 22 ms); the error goes the way of Q6 |
| a scoped service throws in `Dispose` | `DisposeAsync` of the tab throws. **Stock: the renderer stays behind.** Cure: dispose the inner web view in `finally` (4.3). The other services of that tab are not disposed in either host |

### Q4 Objects in, services out, title

All of it works, the same in both hosts:

- `RootComponent.Parameters["Tab"] = tabContext`: the component gets the very same object.
- Services out: the root component writes `NavigationManager`/`IServiceProvider` into the `TabContext` in `OnInitialized`, or
  `await view.TryDispatchAsync(sp => ...)`. Same instances as in the page; different ones in every tab.
- `StartPath = "/tablo?q=12"` works with a query. WPF may call `Nav.NavigateTo`, and `NavigationLock` is asked then.
- `<PageTitle>` reaches `CoreWebView2.DocumentTitleChanged` only if `HeadOutlet` is a second root component with selector `head::after`.

Traps:

- **A reload (also F5) builds a NEW scope**: services and `NavigationManager` are replaced, the old service is disposed. Never keep them in WPF
  for long; let the root component write them anew. The old manager still moves the page without an error.
- Closing a tab does NOT ask `NavigationLock`. "Unsaved changes" on close needs its own flag in the `TabContext`.
- The title goes through `0.0.0.1/...` and the title of `index.html` before the real one. Ignore these two.
- After closing, `TryDispatchAsync` answers `False` in the stock control but still `True` in my own host: check the own "closed" flag.
- A `StartPath` such as `C:/...` becomes a `file:///` address and goes the way of external links.

### Q5 Links

| Click | Default, stock | With the capture script (4.4) |
|---|---|---|
| plain in-app link | stays in the page | same |
| in-app `target=_blank`, Ctrl, Shift, middle click, `window.open`, `MudButton Target=_blank` | **external browser with `https://0.0.0.1/...`** | message to WPF, nothing else happens |
| external link in the same window, `mailto:` | `UrlLoading`, strategy `OpenExternally`, can be cancelled | same |
| external `_blank`, Ctrl+click on an external link | external browser | same |

- The built-in `NewWindowRequested` handler ignores `e.Handled = true` of an earlier handler and does not ask `UrlLoading`. So an own handler
  alone cannot stop the browser in the stock control. Two things work: the capture script, or removing the handler by reflection.
- The script gives more: it tells a background tab (Ctrl, middle) from a foreground one. `NewWindowRequested` does not carry that.
- The own host has no such handler: 0 launches, our `NewWindowRequested` and `NavigationStarting` decide. Use the script there too.
- No browser was opened in any test.

### Q6 Unhandled exceptions

| Where | Process | What WPF sees | Tab |
|---|---|---|---|
| event handler (sync, async), rendering, `OnInitializedAsync`, MudDialog content | lives | **nothing**: no Dispatcher or AppDomain event, no `ILogger` line; only `TaskScheduler.UnobservedTaskException` at some later GC | dead, shows `#blazor-error-ui`; the others live on |
| lost task (`_ = FooAsync()`) | lives | `UnobservedTaskException` later | lives |
| `async void` | **dies** unless handled | `Application.DispatcherUnhandledException`; `e.Handled = true` keeps app and tab | lives |

- So nothing needs to be marked as handled for the normal cases, but **nobody is told and nothing is logged**. The renderer only sends the message
  `__bwv:["NotifyUnhandledException", text, stack]` to the page. Forward it (4.5) and log it.
- An `ErrorBoundary` around everything in the root component (Mud providers AND `Router`) catches all of them, MudDialog included, and writes an
  `ILogger` error. The tab can be closed normally (8 to 31 ms), and `Recover()` builds the page anew. Measured too: with the boundary only around the
  `Router` and the providers outside it, it catches event and render errors of the page, but a dialog's exception goes past it and the tab is dead (both hosts; it then
  closes in 15 to 19 ms with the answers of Q3, and hangs without them).

### Q7 Killed processes

- Every tab has its own renderer; the browser process, GPU and utility processes are shared.
- Renderer killed: `ProcessFailed` with `RenderProcessExited` in that tab only. The others answer. `Reload()` brings the tab back at its
  address in about 100 ms (new scope, entered text is gone).
- Browser process killed: `ProcessFailed` with `BrowserProcessExited` in every tab, `CoreWebView2` is null, C# still has the addresses. All tabs
  rebuilt at their old address: 111 to 733 ms each; closing the dead ones: 0 to 11 ms when the JS calls are answered (Q3). The own host must also create a new
  `CoreWebView2Environment`; it drops the shared one in `ProcessFailed`.
- After `Environment.Exit`, `Kill`, `FailFast`, `taskkill` or a normal end, the next start is fine (1.2 to 1.9 s).
- **Trap:** if a browser process of a dead app stays behind, the next start on the same folder never finishes its initialisation (waited 60 s).
  Seen only when a tool had killed part of the process tree. Put a time limit on it and go to a second folder then.

### Q8 Keys, menus, saving

Key messages were posted to my own web view only, off screen, so the owner's keyboard was not used. Both hosts behave the same:

| Key | Default | Why it matters |
|---|---|---|
| F5, Ctrl+R | reloads | new DI scope, everything typed is gone |
| Ctrl+P | the browser's print window inside the page, default printer chosen (`shots/bgkey-bgkeys-hwnd-Ctrl_P.png`) | prints with header, footer and its own margins, past our settings |
| Ctrl+F, F3 | the browser's search bar, a small window of its own; it takes the focus | harmless, but not ours |
| Ctrl + / - | zooms 1.00 -> 1.10 -> 1.00 | harmless |
| F12 | stock: nothing. Own host: DevTools window, until `AreDevToolsEnabled = false` is set | set it |
| Ctrl+S, F7, Alt+Left | nothing seen (the page had no history) | |

Three ways to switch them off, each tried with all of these keys in both hosts:

| Way | Browser function | The page sees the key |
|---|---|---|
| `Settings.AreBrowserAcceleratorKeysEnabled = false` | all off at once | yes |
| `PreviewKeyDown` of the WPF window, `e.Handled = true` | off for the keys you choose | no |
| `CoreWebView2Controller.AcceleratorKeyPressed`: `Handled = true`, or `IsBrowserAcceleratorKeyEnabled = false` | off for the keys you choose | no, or yes |

The third one is out of reach without reflection: both WPF controls keep the controller private (`m_webview2Base`). It is not needed either, because the
controls pass all the Ctrl, Alt and F keys I tried, and Escape, on to WPF as a normal `PreviewKeyDown`, also while the focus is inside the page. Plain letters do not come.
**Use the setting for all, and WPF for our own shortcuts.** With the focus inside the page, `KeyBinding`s of the WPF window for Ctrl+W, Ctrl+T, Ctrl+Tab, Ctrl+1, F5 and Ctrl+P
all ran, in both hosts, and a key that a `KeyBinding` takes no longer reaches the browser: no reload, no print window. The page still gets Tab, Enter, Escape and Ctrl+C.

Settings as the host leaves them: `AreBrowserAcceleratorKeysEnabled` true, `AreDefaultContextMenusEnabled` **false** (the host turns it off),
`AreDevToolsEnabled` only with `AddBlazorWebViewDeveloperTools()`, `IsPasswordAutosaveEnabled` false, **`IsGeneralAutofillEnabled` true**,
zoom, pinch and swipe navigation true, status bar false. Turn off autofill, pinch and swipe.

### Q9 Nothing on disk

- **Private mode works in the stock control**: set `WebView.CreationProperties` inside `BlazorWebViewInitializing` (4.1). In the own host it is
  `CreateCoreWebView2ControllerOptions().IsInPrivateModeEnabled`. `localStorage` is shared between the tabs while the app runs (the `storage`
  event too) and gone afterwards; `sessionStorage` is per tab. The next start read null and the marker text was nowhere in the folder.
- Without private mode the marker stood in clear text in `EBWebView/Default/Local Storage/leveldb`.
- **Consequence for the app:** `LabelPrintPage.razor` keeps the label settings in `localStorage`. With private mode they are gone at every restart. The desktop app needs
  another place for them, behind an interface.
- Private mode still writes a folder (161 files, 2.3 MB after a short run), without page data. Two things grow in it:
  - **Browser components:** after some minutes Edge loads its own parts from the Internet: 24 MB in a 200 s run (`Subresource Filter` 13.4,
    `component_crx_cache` 5.3, `Speech Recognition` 2.6, ...). With `--disable-component-update`: 4.9 MB in all. A new folder at every start
    would load them again each time, so **keep one fixed folder**.
  - **Crash dumps** in `EBWebView/Crashpad/reports`: 46 MB (up to 33.6 MB a file) after one crash of the app or of a process. Mine held the app's address, no
    page text. Delete them at start. `IsCustomCrashReportingEnabled = true` is accepted; by its documentation the dumps are then not
    sent to Microsoft (sending itself not observed).
- `IsReputationCheckingRequired = false` also stops the SmartScreen data. Reasonable here, as the view never opens foreign pages.
- Clearing at start is practical: 200 to 300 files go in 33 to 38 ms, as long as no process uses the folder.
- The default folder is `%LocalAppData%\<assembly>.WebView2`.

### Q10 Printing HTML

**CSS decides everything except the paper.** `@page { size: A4 }` does not set the paper: without `PageWidth`/`PageHeight` you get US Letter and
everything shrinks (the 63.5 mm box became 59.8 mm). Backgrounds are off by default. Needed settings: 4.6.

| Wanted in mm | PDF (`PrintToPdfStreamAsync`) | Trial printer (`PrintAsync`) |
|---|---|---|
| page 210 x 297 | 209.89 x 297.01 | 210.02 x 297.01 |
| A4 page, box at 12 / 12, 50 x 20 | 11.94 / 12.19, 49.95 x 20.07 | 12.02 / 11.94, 50.11 x 20.07 |
| label at 10 / 15, 63.5 x 38.1 | 10.08 / 15.07, 63.42 x 38.10 | 10.16 / 15.07, 63.57 x 38.18 |
| label at 120 / 240, 50 x 30 | 120.06 / 239.86, 49.95 x 29.89 | 120.29 / 240.20, 50.11 x 29.97 |

Page counts were right (3 and 2), no extra blank page. Measured on a 300 dpi raster, so about 0.1 mm of this is reading error.

- Margins in the settings have no effect when the CSS has `@page { margin }`. `ScaleFactor` and header/footer do change the result: 1 and off.
- `print-color-adjust: exact` prints backgrounds even when `ShouldPrintBackgrounds` is false.
- Unknown printer name: returns `PrinterUnavailable` after 7 ms, no exception. Empty or null name: by the documentation the default printer;
  **not run on purpose**, so always set the name.
- Two tabs at once: both fine. **The same tab twice at once: the second call throws** `COMException` (0x80070006 for PDF, 0x80004004 for
  `PrintAsync`). One print at a time per tab.
- Hidden, suspended and never shown tabs print correctly, and `@media print` applies.
- **Trap:** printing before the page is rendered prints "Yükleniyor" and still returns `Succeeded`. Let the page say when it is ready.
- **The shared pages print by themselves:** `JS.InvokeVoidAsync("print")` in `A4Page.razor`, `LabelPrintPage.razor` and `PutawayDetailPage.razor`. In a web view that opens
  the browser's print window inside the tab (`shots/jsprint-hwnd-default-etiket.png`), past our settings, and the call is not answered until the user closes it.
  One line in the startup script hands it to WPF, without touching the pages (4.4). Tried in both hosts: message at once, then `PrintToPdfStreamAsync` from the handler works.

With the trial printer (29 jobs in all, ids 3 to 31 without a gap): no window ever appeared, status `Succeeded`, the call took 0.4 to 0.8 s, the file was there
after 1.1 to 1.8 s. So `Succeeded` means "handed to the spooler", not "printed". The job carries the page title.

**Every way of printing moves the Windows default printer** while "Let Windows manage my default printer" is on. Each was tried alone, starting
from the restored default:

| Way | Default moved after |
|---|---|
| `PrintAsync` | 387 and 411 ms |
| `XpsDocumentWriter` | 317 ms |
| `PrintQueue.AddJob` with an .xps file | 316 ms |
| GDI `PrintDocument` | 464 ms |

None leaves it alone: Windows does it when the job starts. Setting it back at once, with the job still in the queue, held, and the job still
printed. So: remember the default before printing and set it back (`SetDefaultPrinter`) as soon as it moved, or leave it and always print by name.

### Q11 Printing a finished PDF

`Windows.Data.Pdf` -> 300 dpi images -> `FixedDocument` -> `XpsDocumentWriter` works, silent, page 209.89 x 297.01 mm, boxes within 0.3 mm.

| 3-page A4 document | Raster | Call | File ready | Size |
|---|---|---|---|---|
| `PrintAsync` (HTML, for comparison) | | 573 to 777 ms | 1.6 to 1.8 s | 294 KB |
| 200 dpi | 201 ms | 425 ms | 1.4 s | 986 KB |
| **300 dpi** | 427 ms | 498 ms | 1.5 s | 1911 KB |
| 600 dpi | 1578 ms | 1491 ms | 2.7 s | 4960 KB |

- Labels at 300 dpi: 10.16 / 15.16, 63.25 x 37.93 and 120.14 / 239.95. As an .xps file: 10.12 / 15.11, 63.33 x 38.02.
- Sharpness (soft edge pixels per solid pixel, `shots/sharpness.png`): source 0.05, `PrintAsync` 0.07, raster 0.27 to 0.31. `PrintAsync` keeps text as text.
- `Write` blocks the calling thread: use an own STA thread. Unknown printer: `PrintQueueException`.
- GDI works too (10.16 / 15.07, 63.32 x 38.10) but is slower, and its origin is the corner of the PRINTABLE area: on a real printer everything moves by the
  hard margin unless `HardMarginX/Y` is subtracted. The trial printer has none, so this could not be seen.
- **A WebView2 that opens the PDF and prints it is the better way, against my first guess.** A plain classic `WebView2` navigates to the file, waits for
  `NavigationCompleted` (14 to 23 ms) and calls `PrintAsync` with the same settings as for HTML. To the trial printer: silent, `Succeeded`, boxes within 0.3 mm
  (labels 10.16 / 15.07, 63.49 x 38.18 and 120.29 / 240.11), 286 KB instead of 1911, text as sharp as from HTML (0.07). Slower call: 1.3 to 1.5 s, file after
  2.0 to 2.6 s. The job carries the file name. `PrintToPdfStreamAsync` of a shown PDF gives back the same positions and size, even 0 ms after
  `NavigationCompleted`. It worked with the web view outside the screen; a collapsed one was not tried for PDFs.

**Single path: `PrintAsync` for both, HTML directly and a finished PDF through a web view.** One set of settings, one status, text and barcodes stay sharp, no raster code.
All ways were within 0.3 mm here, so the trial printer does not separate them. **For labels use the HTML page**: its size comes from our own CSS, while the PDF viewer
might shrink a page to the printable area on a printer with margins (the trial printer has none, so I could not see it; 204 of 210 mm would be 3 %, far too much for labels,
harmless for a quote). Keep the raster way as plan B for PDFs: there our own code sets the size. What lies in the 3 mm strip is cut off in any case, so no label content there.

**What carries over to the Epson L3250:** silence, status codes, paper and CSS rules, positions as far as the application is concerned, one print per
tab, the moving default printer. **What does not:** its 3 mm unprintable strip, its paper names and "borderless/fit" options (one of them can scale by some
percent: print one sheet and measure it), colour and speed, paper feed tolerance (often near 1 mm on such a printer, more than all errors above),
messages for no paper or ink, two-sided printing (this model has no automatic duplex as far as I know; check).

### Q12 Size and start

| win-x64 publish | Files | Folder | Zip |
|---|---|---|---|
| self-contained | 318 | 195.1 MB | 75.0 MB |
| self-contained + ReadyToRun | 318 | 231.5 MB | 86.1 MB |
| framework-dependent | 54 | 39.8 MB | 10.1 MB |

`Microsoft.Windows.SDK.NET.dll` alone is 23.7 MB in each (needed for `Windows.Data.Pdf`), `MudBlazor.dll` 9.9 MB. `SatelliteResourceLanguages=tr` keeps the
language folders out. The WebView2 runtime is not included; Windows 11 has it, Windows 10 mostly.

Process start to first painted page, 4 warm starts each on this fast machine: self-contained 1.11 to 1.25 s, framework-dependent 1.13 to 1.20 s, ReadyToRun 1.00 to 1.10 s.
The empty window is there after about 0.4 s. The very first run of a fresh folder took 2.2 s. ReadyToRun saves about 0.1 s here; on a slow PC it is likely to be worth more.

## 4. Code that worked

### 4.1 Stock control

```csharp
var view = new BlazorWebView { HostPage = "wwwroot/index.html", StartPath = tab.StartPath };
view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(TabRoot),
    Parameters = new Dictionary<string, object?> { ["Tab"] = tab } });
view.RootComponents.Add(new RootComponent { Selector = "head::after", ComponentType = typeof(HeadOutlet) });
view.BlazorWebViewInitializing = (s, e) =>
{
    e.UserDataFolder = folder;
    e.EnvironmentOptions = new() { Language = "tr-TR", IsCustomCrashReportingEnabled = true,
        AdditionalBrowserArguments = "--disable-component-update" };
    ((BlazorWebView)s!).WebView.CreationProperties =
        new CoreWebView2CreationProperties { IsInPrivateModeEnabled = true, UserDataFolder = folder };
};
view.BlazorWebViewInitialized = (s, e) => Ready(e.WebView.CoreWebView2);
view.Services = services;                       // last: this starts it
```

### 4.2 Own host, the parts that matter (`Host.cs`, `HwndHost2`)

```csharp
env ??= await CoreWebView2Environment.CreateAsync(null, folder, options);        // shared by all tabs
var co = env.CreateCoreWebView2ControllerOptions(); co.IsInPrivateModeEnabled = true;
await web.EnsureCoreWebView2Async(env, co);      if (disposed) return;            // check after every await
var manager = new Manager(web, env, services, new WpfDispatcher(...), fileProvider, new RootComponentsCollection().JSComponents);
await manager.AddRootComponentAsync(typeof(TabRoot), "#app", ParameterView.FromDictionary(...));
await manager.AddRootComponentAsync(typeof(HeadOutlet), "head::after", ParameterView.Empty);
await core.AddScriptToExecuteOnDocumentCreatedAsync("window.external={sendMessage:m=>window.chrome.webview.postMessage(m)," +
    "receiveMessage:cb=>window.chrome.webview.addEventListener('message',e=>cb(e.data))};");
manager.Navigate(tab.StartPath);

// settings, same for both hosts
var s = core.Settings;
s.AreBrowserAcceleratorKeysEnabled = s.AreDefaultContextMenusEnabled = s.AreDevToolsEnabled = s.IsStatusBarEnabled = false;
s.IsZoomControlEnabled = s.IsPinchZoomEnabled = s.IsSwipeNavigationEnabled = false;
s.IsGeneralAutofillEnabled = s.IsPasswordAutosaveEnabled = s.IsReputationCheckingRequired = false;

sealed class Manager : WebViewManager              // base address https://0.0.0.1/, host page "index.html"
{   // constructor: AddWebResourceRequestedFilter(base + "*", All); WebResourceRequested -> TryGetResponseContent(uri without query, ...)
    // -> env.CreateWebResourceResponse; NavigationStarting: cancel every foreign address;
    // WebMessageReceived: if it is a string: if (CallId(text, "EndInvokeJS") is { } id) open.Remove(id); MessageReceived(new Uri(e.Source), text)
    readonly HashSet<long> open = [];              // JS calls the page has not answered yet
    bool closing;
    protected override void NavigateCore(Uri u) => web.CoreWebView2.Navigate(u.AbsoluteUri);
    protected override void SendMessage(string m)  // runs on the UI thread
    {
        if (m.StartsWith("__bwv:[\"NotifyUnhandledException\"")) BrokenWith(m);   // log it, mark the tab as broken
        if (CallId(m, "BeginInvokeJS") is { } id) { if (closing) { Answer(id); return; } open.Add(id); }
        if (!closing) web.CoreWebView2?.PostWebMessageAsString(m);
    }
    public void StopWaitingForPage() { closing = true; foreach (var id in open) Answer(id); open.Clear(); }
    void Answer(long id)                           // as if the page had run the call; null is the normal answer of a void call
    {
        var reply = "__bwv:" + JsonSerializer.Serialize(new object[] { "EndInvokeJS", id, true, $"[{id},true,null]" });
        _ = Application.Current.Dispatcher.BeginInvoke(() => MessageReceived(baseUri, reply));
    }
    static long? CallId(string m, string kind)
    {
        var begin = $"__bwv:[\"{kind}\",";
        return m.StartsWith(begin, StringComparison.Ordinal)
            ? long.Parse(m.AsSpan(begin.Length, m.IndexOf(',', begin.Length) - begin.Length)) : null;
    }
}
```

### 4.3 Closing a tab

```csharp
async Task CloseAsync(AppTab tab)                 // UI thread; ask about unsaved changes BEFORE, NavigationLock is not asked
{
    area.Children.Remove(tab.Element);
    try { await tab.DisposeAsync(); } catch (Exception e) { log.LogError(e, "Closing tab {Id}", tab.Id); }
}

// own host
public async ValueTask DisposeAsync()
{
    if (disposed) return; disposed = true;
    try { if (manager is not null) { manager.StopWaitingForPage(); await manager.DisposeAsync(); } }
    finally { web.Dispose(); }
}

// stock control: the same from outside. EndInvokeJS is public, only the list of open calls needs reflection
static async Task DisposeAsync(BlazorWebView view, JSRuntime? js)                // js: the tab's IJSRuntime, kept in the TabContext
{
    var web = view.WebView;
    try
    {
        var done = view.DisposeAsync().AsTask();
        while (js is not null && !done.IsCompleted)
        {
            foreach (long id in OpenCalls(js).Keys) DotNetDispatcher.EndInvokeJS(js, $"[{id},true,null]");
            await Task.Delay(5);
        }
        await done;
    }
    finally { web?.Dispose(); }
}
static IDictionary OpenCalls(JSRuntime js) =>
    (IDictionary)typeof(JSRuntime).GetField("_pendingTasks", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(js)!;
// without any reflection: answer the ids 1 to 20000 instead, unknown ones are ignored (4 to 45 ms)
```

In the own host, JS calls made while closing no longer reach the page: a component that stores something in `localStorage` in `DisposeAsync` must do it earlier.

### 4.4 Links to app tabs

```js
(() => {
  const send = (u, bg) => window.chrome.webview.postMessage('tab:' + (bg ? 'bg:' : 'fg:') + u);      // a plain string: Blazor ignores it
  const inApp = h => { try { return new URL(h, document.baseURI).origin === location.origin; } catch { return false; } };
  const handler = e => {
    const a = e.composedPath().find(n => n instanceof HTMLAnchorElement && n.href);
    if (!a || a.hasAttribute('download') || !inApp(a.href)) return;
    if (!(e.button === 1 || e.ctrlKey || e.metaKey || e.shiftKey || (a.target && a.target !== '_self'))) return;
    e.preventDefault();
    send(a.href, e.button === 1 || e.ctrlKey || e.metaKey);
  };
  document.addEventListener('click', handler, true);
  document.addEventListener('auxclick', e => { if (e.button === 1) handler(e); }, true);
  window.print = () => window.chrome.webview.postMessage('tab:print');                                // the pages' own print buttons: WPF prints
  const open = window.open;
  window.open = (u, ...r) => { if (u && inApp(u)) { send(new URL(u, document.baseURI).href, false); return null; } return open.call(window, u, ...r); };
})();
```

Put in with `AddScriptToExecuteOnDocumentCreatedAsync`, read in `CoreWebView2.WebMessageReceived`. Removing the built-in handler instead (stock only):

```csharp
var manager = typeof(BlazorWebView).GetField("_webviewManager", NonPublic | Instance)!.GetValue(view)!;
var method = manager.GetType().GetMethod("CoreWebView2_NewWindowRequested", NonPublic | Instance)!;
core.NewWindowRequested -= method.CreateDelegate<EventHandler<CoreWebView2NewWindowRequestedEventArgs>>(manager);
```

### 4.5 Exceptions

```razor
@* root component: providers AND router inside *@
<ErrorBoundary @ref="all">
    <ChildContent><MudThemeProvider /><MudPopoverProvider /><MudDialogProvider /><MudSnackbarProvider /><Router ... /></ChildContent>
    <ErrorContent Context="ex"><button @onclick="() => all!.Recover()">Yeniden dene</button></ErrorContent>
</ErrorBoundary>
```

```js
// stock control: pass on what the boundary did not catch. The own host sees the same text in SendMessage.
window.chrome.webview.addEventListener('message', e => {
  if (typeof e.data === 'string' && e.data.startsWith('__bwv:["NotifyUnhandledException"'))
    window.chrome.webview.postMessage('tab:error:' + e.data.slice(6));
});
```

### 4.6 Printing

```csharp
// HTML
var s = core.Environment.CreatePrintSettings();
s.PrinterName = name;                                                            // never empty: that means the default printer
s.PageWidth = 210 / 25.4; s.PageHeight = 297 / 25.4; s.MediaSize = CoreWebView2PrintMediaSize.Custom;
s.ShouldPrintBackgrounds = true; s.ShouldPrintHeaderAndFooter = false; s.ScaleFactor = 1;
var status = await core.PrintAsync(s);                                           // one at a time per tab

// a finished PDF, first choice: a plain classic WebView2 (no Blazor) opens it, then the same settings and the same call
web.CoreWebView2.Navigate(new Uri(path).AbsoluteUri);                            // wait for NavigationCompleted with IsSuccess
var status = await web.CoreWebView2.PrintAsync(s);

// a finished PDF, plan B: pages from Windows.Data.Pdf at 300 dpi, on an own STA thread
using var server = new LocalPrintServer(); using var queue = server.GetPrintQueue(name);
var ticket = queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, new PrintTicket
    { PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4), PageOrientation = PageOrientation.Portrait, CopyCount = 1 });
PrintQueue.CreateXpsDocumentWriter(queue).Write(fixedDocument, ticket.ValidatedPrintTicket);   // Image: width mm * 96 / 25.4, Stretch.Fill
```

## 5. Not tested

- **Any other machine:** slow office PCs, integrated graphics, Windows 10, other scaling than 100 %, several screens, a real Remote Desktop session (only software
  rendering was forced, see Q1).
- **A real printer:** the Epson's 3 mm strip, its paper names and scaling options, no paper or offline, and how the PDF viewer scales on a printer with margins.
  `PrintAsync` with an empty or null printer name was left out on purpose, because it goes to the default printer.
- **Real mouse and keyboard:** the owner was using the PC. Clicks came from the DevTools protocol, keys as messages to my own web view. So not seen: dragging the window
  frame by hand, drag and drop inside a page (#36128), touch, AltGr characters such as @ and accented input.
- Whether the picture comes back after lock and unlock, sleep or a graphics driver restart (after the screen saver it did).
- A real maximise while another tab is hidden (two small sizes instead), moving a tab to a second window.
- Downloads, file upload, camera, clipboard, screen readers, the SignalR connection and the sign-in of the real app. The spike used sample pages, not the real ones.
- Days of use, and the WebView2 runtime updating itself while the app is open.
- The very first start after a reboot or on a PC without the WebView2 runtime.
- The old package 9.0.120 beyond opening and closing tabs.
