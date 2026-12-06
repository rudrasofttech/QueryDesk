using QueryDesk.Core.Models;

namespace QueryDesk.Core.Providers;

/// <summary>
/// Entry point for one database engine. The UI only ever talks to these interfaces;
/// everything engine-specific (driver, SQL dialect, catalog queries, batch separators)
/// lives behind them. Adding PostgreSQL later means adding one more implementation and
/// one DI registration — no UI changes.
/// </summary>
public interface IDataProvider
{
    /// <summary>Stable id persisted in connections.json (e.g. "sqlserver").</summary>
    string Id { get; }

    /// <summary>Human-readable name ("SQL Server").</summary>
    string DisplayName { get; }

    /// <summary>Editor language id (e.g. "tsql"). The UI maps it to a highlighting definition.</summary>
    string LanguageId { get; }

    IReadOnlyList<AuthenticationKind> SupportedAuthentication { get; }

    IConnectionManager Connections { get; }

    IQueryExecutor Executor { get; }

    IObjectExplorerProvider Explorer { get; }
}

/// <summary>Opens and validates server connections for one provider.</summary>
public interface IConnectionManager
{
    /// <summary>Opens and closes a connection, reporting success or the server's error. Never throws for connection failures.</summary>
    Task<ConnectionTestResult> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken);

    /// <summary>Validates the profile by connecting once and returns a lightweight handle.</summary>
    Task<IServerConnection> ConnectAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken);
}

/// <summary>
/// A validated connection to a server. Cheap to hold: implementations should not keep a
/// physical connection open (SQL Server uses the driver's pool). Long-lived physical
/// connections belong to <see cref="IQuerySession"/>.
/// </summary>
public interface IServerConnection : IAsyncDisposable
{
    ConnectionProfile Profile { get; }

    ServerInfo Server { get; }

    /// <summary>Opens a dedicated session (one per query tab) so SET options, temp tables and USE persist between runs.</summary>
    Task<IQuerySession> OpenSessionAsync(string? database, CancellationToken cancellationToken);
}

/// <summary>A dedicated physical connection owned by one query tab.</summary>
public interface IQuerySession : IAsyncDisposable
{
    /// <summary>Database currently in use (tracks USE statements executed by the user).</summary>
    string? CurrentDatabase { get; }

    Task ChangeDatabaseAsync(string database, CancellationToken cancellationToken);
}

/// <summary>Executes scripts and streams results to an observer.</summary>
public interface IQueryExecutor
{
    /// <summary>
    /// Splits <paramref name="script"/> into batches (provider-specific rules), executes them in order
    /// on <paramref name="session"/>, and pushes result rows and messages to <paramref name="observer"/>
    /// as they arrive. Rows are never accumulated by the executor itself.
    /// Errors in one batch are reported as messages and execution continues with the next batch.
    /// </summary>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
    Task<ExecutionSummary> ExecuteAsync(
        IQuerySession session,
        string script,
        IExecutionObserver observer,
        ExecutionOptions options,
        CancellationToken cancellationToken);
}

/// <summary>Lazy, on-demand catalog browsing.</summary>
public interface IObjectExplorerProvider
{
    /// <summary>
    /// Children of <paramref name="parent"/>; <c>null</c> means the server root.
    /// Called only when the user expands a node — nothing is prefetched.
    /// </summary>
    Task<IReadOnlyList<ExplorerNode>> GetChildrenAsync(IServerConnection connection, ExplorerNode? parent, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetDatabasesAsync(IServerConnection connection, CancellationToken cancellationToken);

    /// <summary>All tables, views, procedures and functions in a database, flat, for Quick Search (Ctrl+P).</summary>
    Task<IReadOnlyList<ExplorerNode>> GetSearchableObjectsAsync(IServerConnection connection, string database, CancellationToken cancellationToken);

    /// <summary>Script to open when the user activates a node (e.g. SELECT TOP (1000) for a table), or null.</summary>
    string? BuildDefaultScript(ExplorerNode node);

    /// <summary>
    /// Scripts an object, ready to edit and execute. Programmable objects are scripted from their stored
    /// definition; tables are generated from catalog metadata (CREATE TABLE, DROP, and DML templates).
    /// Only actions where <see cref="ExplorerNode.Supports"/> is true are valid. Returns an explanatory
    /// comment when there is no readable definition (e.g. WITH ENCRYPTION).
    /// </summary>
    Task<string> ScriptObjectAsync(IServerConnection connection, ExplorerNode node, ScriptAction action, CancellationToken cancellationToken);

    /// <summary>
    /// Scripts offered for a node: "New …" templates (e.g. New Stored Procedure on the Stored Procedures
    /// folder, New Trigger on a specific table) and database-level scripts (New / Delete Database).
    /// <paramref name="node"/> is null for the server root. Empty when there are none. No database access.
    /// </summary>
    IReadOnlyList<ObjectTemplate> GetNewObjectTemplates(IServerConnection connection, ExplorerNode? node);
}
