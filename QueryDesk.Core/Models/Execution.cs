namespace QueryDesk.Core.Models;

public sealed record ResultColumn(string Name, string DataTypeName, Type ClrType);

public sealed record ResultSetSchema(IReadOnlyList<ResultColumn> Columns);

public enum MessageKind
{
    Info,
    Warning,
    Error,
}

/// <param name="Line">1-based line in the executed script text, when the server reports one.</param>
/// <param name="Number">Server error/message number, when available.</param>
public sealed record ExecutionMessage(MessageKind Kind, string Text, int? Line = null, int? Number = null);

/// <param name="CommandTimeoutSeconds">0 = no timeout (the usual choice for an interactive client).</param>
public sealed record ExecutionOptions(int CommandTimeoutSeconds = 0);

public sealed record ExecutionSummary(
    int BatchCount,
    int ResultSetCount,
    long RowCount,
    int ErrorCount,
    TimeSpan Elapsed);
