using QueryDesk.Core.Models;

namespace QueryDesk.Core.Providers;

/// <summary>
/// Receives execution output. Methods are called on a background thread, in order.
/// Implementations decide what to do with rows: the results grid buffers up to a limit,
/// the CSV exporter writes straight to disk.
/// </summary>
public interface IExecutionObserver
{
    /// <summary>A new result set is starting. Return the sink that will receive its rows.</summary>
    IResultSink OnResultSetStarted(ResultSetSchema schema);

    void OnMessage(ExecutionMessage message);
}

/// <summary>Receives the rows of one result set.</summary>
public interface IResultSink
{
    /// <summary>
    /// Called once per row. The array is owned by the sink after the call.
    /// Return <c>false</c> to stop receiving rows; the executor then drains the
    /// remaining rows without materialising them so later statements still run.
    /// </summary>
    bool AddRow(object?[] values);

    /// <param name="totalRows">Rows produced by the server, including drained ones.</param>
    /// <param name="truncated">True if the sink stopped accepting before the end.</param>
    void Complete(long totalRows, bool truncated);
}
