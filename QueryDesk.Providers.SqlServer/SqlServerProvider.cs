using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;

namespace QueryDesk.Providers.SqlServer;

/// <summary>
/// SQL Server provider. Construction is trivial and touches no SqlClient types, so the
/// driver assembly is not loaded at startup — only when the user first connects.
/// </summary>
public sealed class SqlServerProvider : IDataProvider
{
    public const string ProviderId = "sqlserver";

    public string Id => ProviderId;

    public string DisplayName => "SQL Server";

    public string LanguageId => "tsql";

    public IReadOnlyList<AuthenticationKind> SupportedAuthentication { get; } =
        [AuthenticationKind.Integrated, AuthenticationKind.Password];

    public IConnectionManager Connections { get; } = new SqlServerConnectionManager();

    public IQueryExecutor Executor { get; } = new SqlServerQueryExecutor();

    public IObjectExplorerProvider Explorer { get; } = new SqlServerObjectExplorer();
}
