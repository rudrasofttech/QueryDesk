using System.Text;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Text;

namespace QueryDesk.Core.Export;

/// <summary>
/// "Execute to CSV": streams every row straight to disk as it is read, so result sets of any
/// size can be exported with flat memory use. The first result set goes to <c>path</c>;
/// later ones to <c>name_2.csv</c>, <c>name_3.csv</c>, … Messages are forwarded to
/// <paramref name="messages"/> so the Messages tab still shows progress and errors.
/// </summary>
public sealed class CsvExportObserver : IExecutionObserver, IDisposable
{
    private readonly string _path;
    private readonly IExecutionObserver? _messages;
    private readonly List<string> _files = [];
    private CsvFileSink? _current;

    public CsvExportObserver(string path, IExecutionObserver? messages)
    {
        _path = path;
        _messages = messages;
    }

    public IReadOnlyList<string> WrittenFiles => _files;

    public IResultSink OnResultSetStarted(ResultSetSchema schema)
    {
        _current?.Dispose();
        var path = _files.Count == 0
            ? _path
            : Path.Combine(
                Path.GetDirectoryName(_path) ?? "",
                $"{Path.GetFileNameWithoutExtension(_path)}_{_files.Count + 1}{Path.GetExtension(_path)}");

        _files.Add(path);
        _current = new CsvFileSink(path, schema, this);
        return _current;
    }

    public void OnMessage(ExecutionMessage message) => _messages?.OnMessage(message);

    public void Dispose() => _current?.Dispose();

    private sealed class CsvFileSink : IResultSink, IDisposable
    {
        private readonly StreamWriter _stream;
        private readonly CsvWriter _csv;
        private readonly string _path;
        private readonly CsvExportObserver _owner;
        private bool _disposed;

        public CsvFileSink(string path, ResultSetSchema schema, CsvExportObserver owner)
        {
            _path = path;
            _owner = owner;

            // UTF-8 with BOM so Excel detects the encoding; 64 KB buffer keeps syscalls rare.
            _stream = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), bufferSize: 1 << 16);
            _csv = new CsvWriter(_stream);
            _csv.WriteFields(schema.Columns.Select(c => c.Name).ToArray());
        }

        public bool AddRow(object?[] values)
        {
            _csv.WriteValues(values);
            return true;
        }

        public void Complete(long totalRows, bool truncated)
        {
            Dispose();
            _owner.OnMessage(new ExecutionMessage(MessageKind.Info, $"{totalRows:N0} rows written to {_path}"));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stream.Dispose();
        }
    }
}
