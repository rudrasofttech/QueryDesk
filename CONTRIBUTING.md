
# Contributing to QueryDesk

Thanks for your interest in QueryDesk! Whether you're fixing a typo, reporting a bug, or building a whole new database provider, your help makes the project better.

This guide explains how to get set up, what we look for in a contribution, and how to get your pull request merged quickly.

By taking part, you agree to follow our [Code of Conduct](CODE_OF_CONDUCT.md).

---

## Contents

- [Ways to contribute](#ways-to-contribute)
- [Reporting bugs](#reporting-bugs)
- [Suggesting features](#suggesting-features)
- [Setting up your environment](#setting-up-your-environment)
- [Project structure](#project-structure)
- [Making a change](#making-a-change)
- [Project principles](#project-principles)
- [Coding guidelines](#coding-guidelines)
- [Testing](#testing)
- [Commit messages](#commit-messages)
- [Pull requests](#pull-requests)
- [Adding a database provider](#adding-a-database-provider)
- [Getting help](#getting-help)

---

## Ways to contribute

You don't have to write code to help:

- **Use QueryDesk and report problems.** Real-world bug reports are among the most valuable contributions.
- **Answer questions** in issues and discussions.
- **Improve documentation:** the README, this guide, code comments, or [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
- **Review pull requests.** A second pair of eyes catches a lot.
- **Write code.** Start with issues labelled [`good first issue`](https://github.com/rudrasofttech/QueryDesk/labels/good%20first%20issue) or [`help wanted`](https://github.com/rudrasofttech/QueryDesk/labels/help%20wanted).

---

## Reporting bugs

Before opening a bug report, please [search existing issues](https://github.com/rudrasofttech/QueryDesk/issues) to see whether it has already been reported.

A good bug report includes:

- **What you did:** the steps to reproduce, as precisely as possible.
- **What you expected** to happen.
- **What actually happened**, with the full error message and a screenshot if it helps.
- **Your environment:**
  - QueryDesk version or commit hash
  - Windows version (e.g. Windows 11 23H2)
  - .NET version (`dotnet --info`)
  - Database: SQL Server version, or Azure SQL Database
- **A minimal SQL script** that triggers the problem, if relevant.

> ⚠️ **Never include passwords, connection strings with credentials, or real customer data** in an issue. Replace them with placeholders.

### Security issues

If you find a security vulnerability (for example, a way to read stored passwords), **do not open a public issue**. Report it privately through GitHub's [private vulnerability reporting](https://github.com/rudrasofttech/QueryDesk/security/advisories/new) instead, so it can be fixed before it is disclosed.

---

## Suggesting features

Feature ideas are welcome. Open an issue describing:

- **The problem** you're trying to solve (not just the solution you have in mind)
- **How you'd expect it to work**, including keyboard shortcuts where relevant
- **Alternatives** you've considered

Please check the [project principles](#project-principles) and the "Out of scope" section of the [README](README.md#out-of-scope) first. QueryDesk is deliberately small, so some good ideas won't fit. If that happens, it isn't a judgement on the idea.

---

## Setting up your environment

### Requirements

- Windows 10 or 11
- [.NET SDK 9](https://dotnet.microsoft.com/download) or later
- Visual Studio 2022 (17.12 or later) with the **.NET desktop development** workload, **or** VS Code / Rider with the .NET CLI
- Access to a SQL Server for manual testing, any one of:
  - [SQL Server Developer Edition](https://www.microsoft.com/sql-server/sql-server-downloads) (free)
  - SQL Server in Docker: `docker run -e "ACCEPT_EULA=Y" -e "MSSQL_SA_PASSWORD=YourStrong!Passw0rd" -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest`
  - An Azure SQL Database

### Get the code

```bash
# 1. Fork the repository on GitHub, then clone your fork
git clone https://github.com/<your-username>/QueryDesk.git
cd QueryDesk

# 2. Keep a reference to the main repository
git remote add upstream https://github.com/rudrasofttech/QueryDesk.git

# 3. Build and run
dotnet build QueryDesk-Sol.sln
dotnet run --project QueryDesk

# 4. Run the tests
dotnet test tests/QueryDesk.Tests
```

> **Tip:** connecting to a local SQL Server with a self-signed certificate? Tick **Trust server certificate** in the connection form.

---

## Project structure

```
QueryDesk-Sol.sln
├── QueryDesk.Core/                  Interfaces, models, storage, services (no UI, no DB driver)
├── QueryDesk.Providers.SqlServer/   All SQL Server-specific code
├── QueryDesk/                       WPF app: Views, ViewModels, Themes, Editor, Results
├── tests/QueryDesk.Tests/           xUnit tests
├── Directory.Build.props            Shared build settings (target framework lives here)
└── Directory.Packages.props         All NuGet package versions, in one place
```

The most important rule: **the UI never talks to the database directly.** It only uses the interfaces in `QueryDesk.Core/Providers`. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the full design.

---

## Making a change

1. **Talk first for anything non-trivial.** For new features, refactors, or anything touching more than a few files, open an issue (or comment on an existing one) before you start. This avoids you spending a weekend on something that can't be merged.
2. **Claim the issue.** Comment that you're working on it so nobody else duplicates the work.
3. **Create a branch** from an up-to-date `main`:
   ```bash
   git fetch upstream
   git checkout -b feature/short-description upstream/main
   ```
   Branch name prefixes: `feature/`, `fix/`, `docs/`, `refactor/`, `test/`.
4. **Keep it focused.** One pull request should do one thing. Unrelated cleanups belong in a separate PR.
5. **Test it**, both with the automated tests and by trying it in the app.

---

## Project principles

These guide every decision in QueryDesk. Pull requests that work against them are unlikely to be merged, however well written.

1. **Performance is a feature.**
   - The app must start in under a second, so don't add work to startup.
   - Load nothing until the user asks for it (e.g. explorer folders load when expanded).
   - Never hold a whole result set in memory unless the user explicitly opts in. Stream instead.
2. **Minimal dependencies.** Every NuGet package adds install size and startup time. A new dependency needs a strong justification and should be discussed in an issue first.
3. **The UI is database-agnostic.** All database-specific code lives in a provider project.
4. **Keyboard first.** New actions get a keyboard shortcut and/or a command palette entry.
5. **No clutter.** No ribbons, no wizards, no large dialogs, no nested windows.
6. **Offline and private.** No telemetry, no cloud services, no network calls except to the user's own databases.

---

## Coding guidelines

### General

- Target the framework set in `Directory.Build.props` and use the C# language version pinned there.
- Nullable reference types are enabled. Don't suppress warnings with `!` unless you're certain, and leave a comment explaining why.
- Follow the existing style: file-scoped namespaces, `_camelCase` private fields, `PascalCase` for everything public.
- Prefer clear code over clever code. Add comments that explain **why**, not **what**.
- Add new package versions to `Directory.Packages.props`, never directly in a `.csproj`.

### Architecture

- **MVVM:** logic belongs in view models and services, not in code-behind. Code-behind is fine for purely visual concerns (focus, scrolling, control-specific glue).
- Use `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]`, `[RelayCommand]`).
- Register services in the DI container in `App.xaml.cs`; don't use a service locator inside view models.
- Keep services **unit-testable**: no WPF types in `QueryDesk.Core`, and abstract platform features behind interfaces (as `IUiDispatcher` and `ISecretProtector` do).

### Async and threading

- I/O is async. Long-running operations accept a `CancellationToken`.
- Never block on async code (`.Result`, `.Wait()`) on the UI thread.
- Inside providers and storage, use `ConfigureAwait(false)`.
- `ConnectionService`, `SettingsService` and view models are UI-thread objects. Don't use `ConfigureAwait(false)` there, because their events must fire on the UI thread.
- Database work must never run on the UI thread.

### UI

- Use the theme brushes (`{DynamicResource QD.Brush.*}`) rather than hard-coded colours, so light and dark themes both work. If you add a new brush key, add it to **both** `Themes/Light.xaml` and `Themes/Dark.xaml`.
- Check your change in both themes.
- Keep templates simple: no animations or heavy visual effects.

### Security

- Passwords are only ever stored via `ISecretProtector` (Windows DPAPI). Never log, display or persist a plaintext password.
- Never build SQL by concatenating user input. Use parameters, or quote identifiers with the provider's quoting helper.

---

## Testing

- Add or update tests for any logic you change in `QueryDesk.Core` or a provider.
- Tests live in `tests/QueryDesk.Tests` and use **xUnit**. Name tests as readable sentences, e.g. `Go_inside_string_literals_is_not_a_separator`.
- Unit tests must not need a database or network access. Use fakes (see `ServiceTests.cs` for examples of a fake provider and fake secret protector).
- For UI changes, describe how you tested manually in your pull request.

```bash
dotnet test tests/QueryDesk.Tests
```

---

## Commit messages

Write messages that will make sense to someone reading the history in a year:

```
Short summary in the imperative mood (max ~72 characters)

Optional body explaining what changed and why, wrapped at ~72
characters. Reference issues like this: Fixes #123
```

Good: `Fix NULL values being copied as empty strings`
Not so good: `fixed stuff`, `WIP`, `changes`

---

## Pull requests

Before opening a pull request, check that:

- [ ] `dotnet build QueryDesk-Sol.sln` succeeds with no new warnings
- [ ] `dotnet test tests/QueryDesk.Tests` passes
- [ ] The change works in both light and dark themes (for UI changes)
- [ ] New actions have a keyboard shortcut or command palette entry
- [ ] No new NuGet dependency without prior discussion
- [ ] Documentation is updated if behaviour changed

In the pull request description:

- Explain **what** changed and **why**
- Link the related issue (`Fixes #123`)
- Include **screenshots or a short GIF** for anything visual
- Mention anything you're unsure about. Reviewers would rather know.

### Review process

- A maintainer will review your PR. You may be asked for changes; this is normal and not a rejection.
- Please respond to review comments, push follow-up commits to the same branch, and mark conversations resolved once addressed.
- Once approved, a maintainer will merge it, usually with a squash merge.
- If your PR has had no response for a week, feel free to leave a polite comment to bump it.

---

## Adding a database provider

New database support (PostgreSQL, MySQL, SQLite, …) is one of the most impactful contributions you can make, and it's well isolated from the rest of the code.

1. **Open an issue first** to discuss the provider and its driver dependency.
2. Create a project `QueryDesk.Providers.<Name>` that references `QueryDesk.Core` and the database driver.
3. Implement the four interfaces from `QueryDesk.Core/Providers`:
   - `IDataProvider`: the entry point (id, display name, supported authentication, language id)
   - `IConnectionManager`: test connections and connect
   - `IQueryExecutor`: execute scripts and **stream** rows to the `IExecutionObserver`
   - `IObjectExplorerProvider`: lazy catalog browsing, quick search and scripting
4. Register it in `App.xaml.cs` with one line: `services.AddSingleton<IDataProvider, YourProvider>();`
5. Optionally add a syntax highlighting definition (`.xshd`) for its SQL dialect, keyed by your `LanguageId`.
6. Add unit tests for any pure logic (script splitting, identifier quoting, scripting).

The SQL Server provider is the reference implementation. Use it as a guide.

---

## Getting help

- **Questions about contributing:** open an issue, or comment on the issue you're working on.
- **Stuck on a pull request:** push what you have, open it as a **draft** PR, and ask. Partial work is a perfectly good way to start a conversation.

Thank you for helping make QueryDesk better! 💚
