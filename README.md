# QueryDesk

A lightweight, keyboard-first SQL Server client for Windows. Closer to VS Code / LINQPad / HeidiSQL than to SSMS.

```
dotnet build QueryDesk-Sol.sln
dotnet test  tests/QueryDesk.Tests
dotnet run   --project QueryDesk
dotnet publish QueryDesk -p:PublishProfile=win-x64     # framework-dependent, ReadyToRun
```

> **Runtime note.** The spec pins .NET 9, which reached end of support on **2026-11-10** (no more security patches).
> The target framework is set in one place, `Directory.Build.props` (`<QueryDeskTfm>net9.0</QueryDeskTfm>`).
> Changing it to `net10.0` (LTS, supported to Nov 2028) is the recommended next step.

---

## Solution layout

| Project | References | Purpose |
|---|---|---|
| `QueryDesk.Core` | nothing | Provider interfaces, models, JSON storage, `ConnectionService`, `SettingsService`, fuzzy matching, CSV, value formatting, find/replace engine, row sorting |
| `QueryDesk.Providers.SqlServer` | Core, Microsoft.Data.SqlClient | **Everything** SQL Server–specific: connection strings, sessions, streaming executor, `GO` splitter, catalog queries |
| `QueryDesk` (WPF) | Core, SqlServer provider, AvalonEdit, MVVM Toolkit, M.E.DependencyInjection | Views, view models, themes, editor integration |
| `tests/QueryDesk.Tests` | Core, SqlServer provider | xUnit tests for the non-UI logic |

The WPF project references the SQL Server provider **only** in the composition root (`App.xaml.cs`, one `AddSingleton<IDataProvider, SqlServerProvider>()` line). No view or view model touches SqlClient types.

Runtime dependencies are five packages: `Microsoft.Data.SqlClient` 7.1, `AvalonEdit`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `System.Security.Cryptography.ProtectedData`. Versions live in `Directory.Packages.props`.

---

## Provider abstraction

```
IDataProvider                         one per engine, resolved by id ("sqlserver") via ProviderRegistry
 ├─ IConnectionManager                TestAsync / ConnectAsync(profile, plaintextPassword)
 │    └─ IServerConnection            validated handle, no open socket; OpenSessionAsync(db)
 │         └─ IQuerySession           one physical connection per query tab
 ├─ IQueryExecutor                    ExecuteAsync(session, script, IExecutionObserver, options, ct)
 └─ IObjectExplorerProvider           GetChildrenAsync(conn, node?) — lazy; GetSearchableObjectsAsync; BuildDefaultScript
```

Decisions:

- **Sessions are per tab.** Temp tables, `SET` options and `USE` survive between runs in one tab, as developers expect from a query window. Sessions open on first execution, so restoring 20 tabs at startup opens zero connections.
- **`IServerConnection` holds no socket.** Explorer queries borrow pooled connections. "Disconnect" clears the pool.
- **Batch splitting (`GO`) lives in the provider.** `GO` is a client convention, not SQL; other engines have different rules (or none).
- **The executor pushes, it doesn't return.** Rows go to an `IExecutionObserver` / `IResultSink` as they are read, so the executor's memory use is one row regardless of result size. The *sink* decides policy: the grid buffers up to a limit, the CSV exporter writes to disk.
- **Passwords never reach providers encrypted, and never reach disk in plaintext.** `ConnectionService` stores DPAPI ciphertext (`ISecretProtector`) and unprotects just-in-time when calling `ConnectAsync`. Providers know nothing about DPAPI; Core knows nothing about Windows.
- **Explorer nodes are provider-neutral** (`ExplorerNode` with `Kind`, `Schema`, `Database`, and an opaque `Tag` the provider uses for things like the SQL Server object type code).

Adding PostgreSQL = a new `QueryDesk.Providers.PostgreSql` project implementing the four interfaces, one DI line, and (optionally) a highlighting definition keyed by its `LanguageId`. The connection editor already reads `SupportedAuthentication` from the provider.

---

## Results: 100k+ rows without blowing memory or the UI thread

```
SqlDataReader (background thread, Task.Run)
   │  one object?[] per row (GetValues; DBNull → null)
   ▼
ResultSetViewModel : IResultSink          batches of ≤2,000 rows or every 125 ms
   │  IUiDispatcher.Post (Background priority — input stays responsive)
   ▼
RowList : IList, INotifyCollectionChanged  append batch, then ONE Reset per dispatcher-idle cycle
   ▼
ResultGrid : DataGrid                      row + column virtualization, recycling, fixed row height
```

- **No `ObservableCollection` for rows.** One `Add` notification per row is what makes naive WPF grids crawl; a coalesced `Reset` with virtualization only regenerates ~40 visible rows.
- **Row cap, not "load everything".** `maxRowsPerResultSet` (default 250,000) bounds memory. Past the cap the executor **drains** the remaining rows without materialising them, so later statements in the batch still run, and the status bar shows `Showing first N of M rows`. `0` = unlimited (explicit opt-in).
- **"Query: Execute to CSV…"** streams any number of rows directly to disk (`CsvExportObserver`). This is the path for huge exports.
- **Sorting** happens on a background thread (`RowSorter`: stable, NULLs first, typed comparison) instead of WPF's `CollectionView`, which compares via reflection.
- **Copy** uses raw values (`ValueFormatter.ToClipboardString`), not the truncated display text. NULL copies as `NULL`; display shows it dimmed and italic so it can't be confused with the string `'NULL'`.
- Column widths are measured once from the first 100 rows. Auto-width over a virtualized grid makes columns jump while scrolling.
- CLR UDT columns (`geography`, `hierarchyid`) fall back to raw bytes instead of failing the query.

---

## Startup (< 1 s) and idle memory (< 50 MB)

What's done:

- **ReadyToRun** publish profile (`Properties/PublishProfiles/win-x64.pubxml`): precompiled native code, very little JIT at startup.
- **Multi-core JIT profile** (`ProfileOptimization`) for whatever R2R doesn't cover.
- **No Generic Host.** Plain `ServiceCollection`; no configuration/logging stacks.
- **Source-generated JSON** (`QueryDeskJson`): no reflection on first load.
- **Nothing connects at startup.** Three small JSON files are read concurrently; SqlClient isn't even loaded until the first connect (`SqlServerProvider` construction touches no SqlClient types).
- **One editor instance.** WPF's `TabControl` reuses one content presenter; tabs swap the bound `TextDocument` (and its undo stack). N tabs cost N text buffers, not N editor visual trees. Caret/scroll position is saved per tab.
- **Only the active theme palette is parsed**; flat, small control templates; no animations.
- Workstation, non-concurrent GC with `System.GC.ConserveMemory=5`. `ResultSetViewModel.Release()` drops row references when results are cleared or the tab closes.

What to measure: cold start to first paint (with ETW / `dotnet-trace`), and **private bytes** after startup. A bare WPF window on .NET is already roughly 25–35 MB, so the 50 MB budget is achievable but tight. Watch it in CI with a startup benchmark.

---

## UI

```
┌──────────────┬───────────────────────────────────────────────┐
│ CONNECTIONS  │ [connection ▾][database ▾] ▶ Run  ■   0.214 s │
│  ● dev       ├───────────────────────────────────────────────┤
│  ○ prod      │ Query 1 ●│ report.sql │                        │
├──────────────┤  1  SELECT TOP (1000) *                       │
│ EXPLORER     │  2  FROM [Sales].[Orders];                    │
│ ▾ dev        ├───────────────────────────────────────────────┤
│   ▸ System…  │ Result 1 (1,000) │ Messages                   │
│   ▾ Sales    │  OrderId │ CustomerId │ OrderDate │ …         │
│     ▸ Tables │                                               │
└──────────────┴───────────────────────────────────────────────┘
 status: server · version          Completed · 1,000 rows   Ln 2, Col 24
```

The spec's four regions stacked vertically would leave an editor a few lines tall on a laptop, so the shell uses the VS Code arrangement: Connections + Explorer in a sidebar, Query Tabs + Results on the right. Same four regions, same order.

- **No modal dialogs.** The connection editor is an inline form in the sidebar. Settings are edited as JSON in a normal tab ("Preferences: Open Settings (JSON)"); saving applies them immediately. Only native file pickers and Yes/No prompts are dialogs.
- **One overlay** serves the command palette (Ctrl+Shift+P) and Quick Search (Ctrl+P): fuzzy filter (`FuzzyMatcher`, optimal-alignment scoring that rewards word starts), keyboard navigation, lazy item loading.
- **Hot exit.** Closing the app never prompts. Unsaved text and open tabs are stored in `workspace.json` and restored, like VS Code. Closing a single dirty tab does prompt.
- **Dark / light / system theme** by swapping one palette dictionary; the native title bar follows (`DWMWA_USE_IMMERSIVE_DARK_MODE`). Built-in selection visuals are themed by overriding `SystemColors` keys rather than re-templating every control.

### Keyboard

| Keys | Action |
|---|---|
| F5 / Ctrl+E | Execute (selection if any, else whole script) |
| Shift+F5 / Ctrl+Break | Stop |
| Ctrl+Shift+P | Command palette |
| Ctrl+P | Quick search tables, views, procedures, functions |
| Ctrl+N / Ctrl+O / Ctrl+S / Ctrl+Shift+S | New / Open / Save / Save As |
| Ctrl+W, Ctrl+F4, middle-click | Close tab |
| Ctrl+F / Ctrl+H / F3 / Shift+F3 | Find / Replace / Next / Previous |
| Ctrl+R | Toggle results panel |
| Ctrl+Shift+E | Export current result set to CSV |
| Ctrl+C / Ctrl+Shift+C | Copy cells / with headers (grid) |
| Enter (explorer) | Open: `SELECT TOP (1000)` for tables/views, `EXEC` for procedures |
| Enter / F2 / Del (connections) | Connect-disconnect / Edit / Delete |

Errors in the Messages tab carry editor line numbers (mapped through `GO` batches and selection offsets). Double-click jumps to the line.

---

## Storage (`%APPDATA%\QueryDesk`)

| File | Contents |
|---|---|
| `settings.json` | Preferences (theme, editor font, row cap, command timeout, …). Hand-editable; comments and trailing commas allowed |
| `connections.json` | Profiles. Passwords as DPAPI (CurrentUser + app entropy) ciphertext only |
| `workspace.json` | Open tabs (including unsaved text), active tab, window placement, pane sizes |

Writes are atomic (temp file + rename). A file that fails to parse is reported, backed up to `*.invalid.bak`, and **never overwritten**. `ConnectionService` refuses to save over an unreadable `connections.json` rather than replace it with an empty list.

The JIT startup profile goes to `%LOCALAPPDATA%\QueryDesk` (machine-local cache, not roamed).

---

## Threading rules

- `ConnectionService`, `SettingsService` and all view models are **UI-thread** objects. Their async methods deliberately don't use `ConfigureAwait(false)`, so their events fire on the UI thread.
- Providers and `JsonFileStore` use `ConfigureAwait(false)` throughout; they never touch UI state.
- Query execution runs inside `Task.Run` so even synchronously-completing driver reads never block the UI thread. Results cross back only through `IUiDispatcher`.
- Every long operation takes a `CancellationToken`: execution (Stop), connection test (30 s), explorer expand (cancelled on refresh/disconnect), quick-search loading (cancelled on close).

---

## Deliberately not in V1

From the spec: Agent, replication, PolyBase, SSIS/SSRS, backup/restore wizards, diagrams, Azure integration, source control.

Also left out on purpose:

- **Entra ID / Azure auth.** SqlClient 7 moved it to `Microsoft.Data.SqlClient.Extensions.Azure`. Not referencing it keeps the install small and honours "no cloud dependencies".
- **IntelliSense.** It needs a T-SQL parser and a metadata cache, which is a V2-sized feature. The provider interface would gain an `ICompletionProvider`.
- **Script object as CREATE/ALTER**, result-to-text mode, execution plans.
- **Encoding detection beyond BOMs.** Files without a BOM are read as UTF-8.

## Verification status

- Core, the batch splitter and all unit tests (54) compile and pass.
- The SQL Server provider compiles against an API-identical stub of the SqlClient surface it uses.
- The WPF project (XAML + code-behind) has **not** been compiled yet. It needs a Windows build. Expect possibly a handful of small fixes on first build.
