<p align="center">
  <img src="QueryDesk/Assets/QueryDesk-1024.png" alt="QueryDesk logo" width="128" />
</p>

<h1 align="center">QueryDesk</h1>

<p align="center">
  <strong>A lightweight, open-source SQL workspace for SQL Server developers.</strong><br />
  Fast to start, keyboard-first, and free of clutter. Think VS Code, not Visual Studio.
</p>

<p align="center">
  <a href="#getting-started">Getting started</a> ·
  <a href="#features">Features</a> ·
  <a href="#contributing">Contributing</a> ·
  <a href="#roadmap">Roadmap</a> ·
  <a href="docs/ARCHITECTURE.md">Architecture</a>
</p>

---

## Why QueryDesk?

SQL Server Management Studio is powerful, but it is also large, slow to start, and built for administrators as much as for developers. Most days, a developer just wants to **open a connection, find a table, write a query and look at the results**.

QueryDesk does that one job well:

- **Starts in under a second.** No splash screen, no waiting.
- **Stays small.** The target is under 50 MB of memory at idle.
- **Is native Windows.** WPF on .NET. No Electron, Chromium or WebView2.
- **Works offline.** No accounts, telemetry or cloud services.
- **Is keyboard-first.** Every action has a shortcut and is in the command palette.

It is inspired by the relationship between VS Code and Visual Studio, and by tools like LinqPad, HeidiSQL and Notepad++.

> **Status: early development (V1).** The core works, but expect rough edges. This is a great time to get involved and shape the project.

## Features

**Connections**
- SQL Server and Azure SQL Database
- Windows and SQL authentication
- Passwords encrypted with Windows DPAPI; never stored in plain text
- Test a connection before saving it

**Object Explorer**
- Databases, tables (with columns), views, stored procedures, functions and triggers
- Loads lazily: nothing is fetched until you expand a node
- **Script as ALTER / CREATE OR ALTER / CREATE / DROP** for views, procedures, functions and triggers

**SQL editor**
- Multiple tabs, T-SQL syntax highlighting, line numbers
- Find and replace with match case, whole word and regex
- Open and save `.sql` files
- Unsaved work is kept when you close the app and restored next time

**Execution and results**
- Run the whole script or just the selection, with `GO` batch support
- Stop a running query; live elapsed-time display
- A virtualized results grid that handles 100,000+ rows smoothly
- Sort, resize columns, copy cells/rows/with headers, export to CSV
- **Execute to CSV** streams results of any size straight to disk
- Errors link back to the line in your script; double-click to jump there

**Productivity**
- `Ctrl+Shift+P` command palette
- `Ctrl+P` fuzzy search across tables, views, procedures, functions and triggers
- Light and dark themes
- Settings in a plain JSON file, edited in a normal tab

## Getting started

### Requirements

- Windows 10 or 11
- [.NET SDK 9](https://dotnet.microsoft.com/download) or later
- Visual Studio 2022 (17.12+), or any editor with the .NET CLI

### Build and run

```bash
git clone https://github.com/rudrasofttech/QueryDesk.git
cd QueryDesk
dotnet build QueryDesk-Sol.sln
dotnet run --project QueryDesk
```

Or open `QueryDesk-Sol.sln` in Visual Studio and press **F5**.

### Run the tests

```bash
dotnet test tests/QueryDesk.Tests
```

### Publish a release build

```bash
dotnet publish QueryDesk -p:PublishProfile=win-x64
```

This produces a framework-dependent, ReadyToRun build in `QueryDesk/bin/publish/win-x64/`. Users need the [.NET Desktop Runtime](https://dotnet.microsoft.com/download) installed.

## Keyboard shortcuts

| Keys | Action |
|---|---|
| `F5` / `Ctrl+E` | Execute (selection, or the whole script) |
| `Shift+F5` | Stop execution |
| `Ctrl+Shift+P` | Command palette |
| `Ctrl+P` | Find a table, view, procedure, function or trigger |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | New query / Open / Save |
| `Ctrl+W` | Close tab |
| `Ctrl+F` / `Ctrl+H` | Find / Replace |
| `Ctrl+R` | Show or hide the results panel |
| `Ctrl+Shift+E` | Export results to CSV |
| `Alt+Enter` (Explorer) | Script the selected object as ALTER |

## How it's built

| Project | What it contains |
|---|---|
| `QueryDesk.Core` | Database-agnostic interfaces, models, storage and services. No UI, no driver. |
| `QueryDesk.Providers.SqlServer` | Everything specific to SQL Server: connections, query execution, `GO` splitting, catalog queries, scripting. |
| `QueryDesk` | The WPF app: views, view models, themes and the editor. |
| `tests/QueryDesk.Tests` | xUnit tests for the non-UI logic. |

**Stack:** .NET · WPF · [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [Microsoft.Data.SqlClient](https://github.com/dotnet/SqlClient) · [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · System.Text.Json

The UI never talks to a database directly. It goes through four interfaces (`IDataProvider`, `IConnectionManager`, `IQueryExecutor`, `IObjectExplorerProvider`), so new databases can be added **without touching the UI**. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the full design and the reasoning behind it.

## Contributing

**Contributions of all sizes are welcome**: bug reports, fixes, features, tests, documentation, design feedback, or simply telling us what you'd want from a SQL tool.

Please read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request, and follow our [Code of Conduct](CODE_OF_CONDUCT.md).

### Ways to help

- **Try it and report what breaks.** Open an [issue](https://github.com/rudrasofttech/QueryDesk/issues) with steps to reproduce, your Windows version, and your SQL Server version or Azure SQL.
- **Pick up an issue.** Look for issues labelled [`good first issue`](https://github.com/rudrasofttech/QueryDesk/labels/good%20first%20issue) or [`help wanted`](https://github.com/rudrasofttech/QueryDesk/labels/help%20wanted).
- **Add a database provider.** PostgreSQL, MySQL and SQLite support are wanted. Each is a self-contained project implementing four interfaces, so it's a good place to make a big contribution without learning the whole codebase.
- **Write tests.** View models and the SQL Server provider in particular need more coverage.
- **Improve the docs**, including this README.

### Pull request workflow

1. **For anything bigger than a small fix, open an issue first** so we can agree on the approach before you invest time.
2. Fork the repository and create a branch from `main`, e.g. `feature/sqlite-provider` or `fix/grid-copy-null`.
3. Make your change and add or update tests where it makes sense.
4. Make sure `dotnet build` and `dotnet test` pass.
5. Open a pull request that describes **what** changed and **why**. Screenshots help for UI changes.

### Before you write code

QueryDesk has a few firm principles. Changes that work against them are unlikely to be merged, so it's worth knowing them up front:

- **Performance is a feature.** Don't add work to startup. Don't load data before the user asks for it. Never hold an entire result set in memory without an explicit opt-in.
- **Keep dependencies minimal.** Every new NuGet package needs a good reason, because it costs install size and startup time.
- **The UI never talks to the database directly.** All database code goes through the provider interfaces.
- **Keyboard first, minimal clicks.** New actions get a shortcut or a command palette entry.
- **No wizards, ribbons or large dialogs.**
- **MVVM:** logic lives in view models and services, not in code-behind. Keep services unit-testable.
- **Async with cancellation:** I/O is async and long operations accept a `CancellationToken`.

### Out of scope

To stay lightweight, these SSMS features are deliberately **not** planned: SQL Agent, replication, PolyBase, SSIS/SSRS, backup and restore wizards, database diagrams, Azure portal integration and source-control integration.

## Roadmap

Ideas for after V1. Discussion and help are welcome on any of them:

- [ ] IntelliSense / autocompletion for tables, columns and keywords
- [ ] Script tables as `CREATE TABLE`
- [ ] Database-level (DDL) triggers in the Explorer
- [ ] Execution plans
- [ ] Results as text
- [ ] PostgreSQL, MySQL and SQLite providers
- [ ] Installer and automatic updates
- [ ] Startup and memory benchmarks in CI

## Where your data lives

QueryDesk keeps everything locally under `%APPDATA%\QueryDesk`:

| File | Contents |
|---|---|
| `settings.json` | Your preferences |
| `connections.json` | Saved connections. Passwords are DPAPI-encrypted and readable only by your Windows account on that machine. |
| `workspace.json` | Open tabs, unsaved text and window layout |

Nothing is sent anywhere.

## License

QueryDesk is open source. See [LICENSE](LICENSE) for details.

## Acknowledgements

QueryDesk is built on excellent open-source work, including [AvalonEdit](https://github.com/icsharpcode/AvalonEdit), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) and [Microsoft.Data.SqlClient](https://github.com/dotnet/SqlClient).

---

<p align="center">Built by <a href="https://www.rudrasofttech.com">Rudra Softtech LLP</a> and contributors.</p>
