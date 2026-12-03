using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;

namespace QueryDesk.Providers.SqlServer;

/// <summary>
/// Streams results row by row to the observer. Nothing is accumulated here: the executor's
/// memory use is one row, whatever the result size. Each GO batch runs in order; an error in
/// one batch is reported (SSMS-style "Msg n, Level n, State n, Line n") and the next batch runs.
/// </summary>
internal sealed class SqlServerQueryExecutor : IQueryExecutor
{
    public async Task<ExecutionSummary> ExecuteAsync(
        IQuerySession session,
        string script,
        IExecutionObserver observer,
        ExecutionOptions options,
        CancellationToken cancellationToken)
    {
        var sqlSession = session as SqlServerSession
            ?? throw new ArgumentException("Session was not created by the SQL Server provider.", nameof(session));

        var stopwatch = Stopwatch.StartNew();
        var batches = TSqlBatchSplitter.Split(script);
        int resultSets = 0, errors = 0, batchesRun = 0;
        long rows = 0;

        if (await sqlSession.EnsureOpenAsync(cancellationToken).ConfigureAwait(false))
        {
            observer.OnMessage(new ExecutionMessage(MessageKind.Warning, "The connection had been closed and was re-opened. Session state (temp tables, SET options) was reset."));
        }

        sqlSession.ActiveObserver = observer;
        try
        {
            bool connectionLost = false;
            foreach (var batch in batches)
            {
                for (int repeat = 0; repeat < batch.RepeatCount && !connectionLost; repeat++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sqlSession.ActiveBatchStartLine = batch.StartLine;
                    batchesRun++;

                    try
                    {
                        var (sets, rowCount) = await ExecuteBatchAsync(
                            sqlSession.Connection, batch.Text, observer, options, cancellationToken).ConfigureAwait(false);
                        resultSets += sets;
                        rows += rowCount;
                    }
                    catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is not OperationCanceledException)
                    {
                        // SqlClient reports user cancellation as SqlException ("Operation cancelled by user").
                        throw new OperationCanceledException("Execution was cancelled.", ex, cancellationToken);
                    }
                    catch (SqlException ex)
                    {
                        errors++;
                        ReportErrors(ex, batch.StartLine, observer);

                        // A severe error (level 20+) kills the connection; stop rather than fail every remaining batch.
                        if (sqlSession.Connection.State != ConnectionState.Open)
                        {
                            observer.OnMessage(new ExecutionMessage(MessageKind.Error, "The connection was closed by the server. Remaining batches were not executed."));
                            connectionLost = true;
                        }
                    }
                }

                if (connectionLost)
                {
                    break;
                }
            }
        }
        finally
        {
            sqlSession.ActiveObserver = null;
            sqlSession.RememberDatabase();
        }

        return new ExecutionSummary(batchesRun, resultSets, rows, errors, stopwatch.Elapsed);
    }

    private static async Task<(int ResultSets, long Rows)> ExecuteBatchAsync(
        SqlConnection connection,
        string sql,
        IExecutionObserver observer,
        ExecutionOptions options,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        command.CommandTimeout = Math.Max(0, options.CommandTimeoutSeconds);
        command.StatementCompleted += (_, e) => observer.OnMessage(new ExecutionMessage(
            MessageKind.Info, e.RecordCount == 1 ? "(1 row affected)" : $"({e.RecordCount:N0} rows affected)"));

        int resultSets = 0;
        long totalRows = 0;

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.Default, cancellationToken).ConfigureAwait(false);
        do
        {
            if (reader.FieldCount == 0)
            {
                continue;
            }

            resultSets++;
            var schema = ReadSchema(reader);
            var sink = observer.OnResultSetStarted(schema);
            int fieldCount = reader.FieldCount;
            bool accepting = true;
            bool slowPath = false;
            long produced = 0, accepted = 0;

            try
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    produced++;
                    if (!accepting)
                    {
                        // Drain without materialising values: keeps memory flat and lets later statements in the batch run.
                        continue;
                    }

                    var values = new object?[fieldCount];
                    if (!slowPath)
                    {
                        try
                        {
                            reader.GetValues(values!);
                        }
                        catch (Exception ex) when (ex is InvalidCastException or FileNotFoundException or IOException or InvalidOperationException)
                        {
                            // CLR UDTs (geography, geometry, hierarchyid) need assemblies that aren't shipped; read column by column instead.
                            slowPath = true;
                        }
                    }

                    if (slowPath)
                    {
                        ReadValuesSafely(reader, values);
                    }

                    for (int i = 0; i < values.Length; i++)
                    {
                        if (values[i] is DBNull)
                        {
                            values[i] = null;
                        }
                    }

                    accepted++;
                    accepting = sink.AddRow(values);
                }
            }
            finally
            {
                // Always close the sink, even when an error (e.g. divide by zero) arrives mid-result,
                // so the grid stops showing "loading" for that result set.
                totalRows += produced;
                sink.Complete(produced, truncated: produced > accepted);
            }
        }
        while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));

        return (resultSets, totalRows);
    }

    private static ResultSetSchema ReadSchema(SqlDataReader reader)
    {
        var columns = new ResultColumn[reader.FieldCount];
        for (int i = 0; i < columns.Length; i++)
        {
            var name = reader.GetName(i);
            Type type;
            try
            {
                type = reader.GetFieldType(i) ?? typeof(object);
            }
            catch (Exception)
            {
                type = typeof(byte[]);
            }

            columns[i] = new ResultColumn(
                string.IsNullOrEmpty(name) ? "(No column name)" : name,
                reader.GetDataTypeName(i),
                type);
        }

        return new ResultSetSchema(columns);
    }

    private static void ReadValuesSafely(SqlDataReader reader, object?[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            try
            {
                values[i] = reader.GetValue(i);
            }
            catch (Exception)
            {
                try
                {
                    var bytes = reader.GetSqlBytes(i);
                    values[i] = bytes.IsNull ? null : bytes.Value;
                }
                catch (Exception)
                {
                    values[i] = $"<{reader.GetDataTypeName(i)}: not displayable>";
                }
            }
        }
    }

    private static void ReportErrors(SqlException ex, int batchStartLine, IExecutionObserver observer)
    {
        foreach (SqlError error in ex.Errors)
        {
            var kind = error.Class > 10 ? MessageKind.Error : MessageKind.Info;
            var line = MapLine(error, batchStartLine);
            var location = string.IsNullOrEmpty(error.Procedure)
                ? $"Line {line ?? error.LineNumber}"
                : $"Procedure {error.Procedure}, Line {error.LineNumber}";

            var text = kind == MessageKind.Error
                ? $"Msg {error.Number}, Level {error.Class}, State {error.State}, {location}{Environment.NewLine}{error.Message}"
                : error.Message;

            observer.OnMessage(new ExecutionMessage(kind, text, line, error.Number));
        }
    }

    /// <summary>Server line numbers are relative to the batch; errors inside a procedure refer to the procedure, not the script.</summary>
    internal static int? MapLine(SqlError error, int batchStartLine) =>
        error.LineNumber > 0 && string.IsNullOrEmpty(error.Procedure)
            ? batchStartLine + error.LineNumber - 1
            : null;
}
