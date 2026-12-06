using System.Diagnostics;
using Microsoft.Data.SqlClient;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;

namespace QueryDesk.Providers.SqlServer;

internal static class SqlConnectionStrings
{
    public static string Build(ConnectionProfile profile, string? password)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = profile.Server,
            ApplicationName = "QueryDesk",
            Encrypt = profile.Encrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = profile.TrustServerCertificate,
            ConnectTimeout = profile.ConnectTimeoutSeconds > 0 ? profile.ConnectTimeoutSeconds : 15,
            Pooling = true,
            MultipleActiveResultSets = false,
            PersistSecurityInfo = false,
        };

        if (!string.IsNullOrWhiteSpace(profile.Database))
        {
            builder.InitialCatalog = profile.Database;
        }

        if (profile.Authentication == AuthenticationKind.Integrated)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = profile.UserName ?? "";
            builder.Password = password ?? "";
        }

        return builder.ConnectionString;
    }
}

internal sealed class SqlServerConnectionManager : IConnectionManager
{
    private const string ServerInfoQuery =
        "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), " +
        "CAST(SERVERPROPERTY('Edition') AS nvarchar(128)), CAST(@@SERVERNAME AS nvarchar(256)), " +
        "CAST(SERVERPROPERTY('EngineEdition') AS int);";

    public async Task<ConnectionTestResult> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await using var connection = new SqlConnection(SqlConnectionStrings.Build(profile, password));
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var info = await ReadServerInfoAsync(connection, cancellationToken).ConfigureAwait(false);
            return new ConnectionTestResult(true, $"Connected · SQL Server {info.DisplayText}", stopwatch.Elapsed, info);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException)
        {
            return new ConnectionTestResult(false, ex.Message, stopwatch.Elapsed);
        }
    }

    public async Task<IServerConnection> ConnectAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        var connectionString = SqlConnectionStrings.Build(profile, password);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var info = await ReadServerInfoAsync(connection, cancellationToken).ConfigureAwait(false);
        return new SqlServerConnection(profile, connectionString, info);
    }

    private static async Task<ServerInfo> ReadServerInfoAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(ServerInfoQuery, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new ServerInfo(
            reader.IsDBNull(0) ? connection.ServerVersion : reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3));
    }
}

/// <summary>
/// Holds a validated connection string only. Catalog queries borrow pooled connections,
/// so an idle server entry in the explorer costs no open socket beyond the pool.
/// </summary>
internal sealed class SqlServerConnection : IServerConnection
{
    public SqlServerConnection(ConnectionProfile profile, string connectionString, ServerInfo server)
    {
        Profile = profile;
        ConnectionString = connectionString;
        Server = server;
    }

    public ConnectionProfile Profile { get; }

    public ServerInfo Server { get; }

    internal string ConnectionString { get; }

    /// <summary>
    /// Connection string targeting <paramref name="database"/> via Initial Catalog. Used instead of
    /// USE / ChangeDatabase because Azure SQL Database supports neither for switching databases.
    /// </summary>
    internal string ConnectionStringFor(string? database)
    {
        if (string.IsNullOrWhiteSpace(database))
        {
            return ConnectionString;
        }

        return new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = database }.ConnectionString;
    }

    public async Task<IQuerySession> OpenSessionAsync(string? database, CancellationToken cancellationToken)
    {
        var connection = await OpenPooledAsync(database, cancellationToken).ConfigureAwait(false);
        return new SqlServerSession(this, connection);
    }

    internal async Task<SqlConnection> OpenPooledAsync(string? database, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(ConnectionStringFor(database));
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        // "Disconnect" should really close sockets, not leave them parked in the pool.
        using var connection = new SqlConnection(ConnectionString);
        SqlConnection.ClearPool(connection);
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// One physical connection per query tab, so temp tables, SET options and USE survive
/// between executions — what developers expect from a query window.
/// </summary>
internal sealed class SqlServerSession : IQuerySession
{
    /// <summary>"USE statement is not supported to switch between databases" (Azure SQL Database).</summary>
    private const int AzureUseNotSupported = 40508;

    private readonly SqlServerConnection _owner;
    private string? _lastDatabase;

    public SqlServerSession(SqlServerConnection owner, SqlConnection connection)
    {
        _owner = owner;
        Attach(connection);
    }

    internal SqlConnection Connection { get; private set; } = null!;

    /// <summary>Where PRINT / informational messages for the running execution go.</summary>
    internal IExecutionObserver? ActiveObserver { get; set; }

    /// <summary>Script line where the running batch starts (maps server line numbers back to the editor).</summary>
    internal int ActiveBatchStartLine { get; set; } = 1;

    public string? CurrentDatabase =>
        Connection.State == System.Data.ConnectionState.Open ? Connection.Database : _lastDatabase;

    public async Task ChangeDatabaseAsync(string database, CancellationToken cancellationToken)
    {
        await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // On-premises: keeps the session (temp tables, SET options) intact.
            await Connection.ChangeDatabaseAsync(database, cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException ex) when (ex.Number == AzureUseNotSupported)
        {
            // Azure SQL Database can't switch databases on an open connection: open a new one on the target database.
            await ReplaceConnectionAsync(database, cancellationToken).ConfigureAwait(false);
        }

        _lastDatabase = Connection.Database;
    }

    /// <summary>Reopens the connection if a severe error or network drop closed it.</summary>
    /// <returns>True if a reconnect happened.</returns>
    internal async Task<bool> EnsureOpenAsync(CancellationToken cancellationToken)
    {
        if (Connection.State == System.Data.ConnectionState.Open)
        {
            return false;
        }

        await ReplaceConnectionAsync(_lastDatabase, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task ReplaceConnectionAsync(string? database, CancellationToken cancellationToken)
    {
        var replacement = await _owner.OpenPooledAsync(database, cancellationToken).ConfigureAwait(false);
        var old = Connection;
        old.InfoMessage -= OnInfoMessage;
        await old.DisposeAsync().ConfigureAwait(false);
        Attach(replacement);
    }

    internal void RememberDatabase()
    {
        if (Connection.State == System.Data.ConnectionState.Open)
        {
            _lastDatabase = Connection.Database;
        }
    }

    private void Attach(SqlConnection connection)
    {
        Connection = connection;
        _lastDatabase = connection.Database;
        connection.InfoMessage += OnInfoMessage;
    }

    private void OnInfoMessage(object sender, SqlInfoMessageEventArgs e)
    {
        var observer = ActiveObserver;
        if (observer is null)
        {
            return;
        }

        foreach (SqlError error in e.Errors)
        {
            // Changed-database / language notices are noise in a query window.
            if (error.Number is 5701 or 5703)
            {
                continue;
            }

            observer.OnMessage(new ExecutionMessage(
                MessageKind.Info,
                error.Message,
                SqlServerQueryExecutor.MapLine(error, ActiveBatchStartLine),
                error.Number));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Connection.InfoMessage -= OnInfoMessage;
        await Connection.DisposeAsync().ConfigureAwait(false);
    }
}
