using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Text;
using QueryDesk.Results;
using QueryDesk.Services;

namespace QueryDesk.ViewModels;

/// <summary>A tab in the results panel.</summary>
public abstract partial class ResultsPage : ObservableObject
{
    [ObservableProperty]
    private string _header = "";
}

/// <summary>
/// Results for one query tab: one page per result set plus a Messages page.
/// Implements <see cref="IExecutionObserver"/>, so the executor pushes into it directly
/// from its background thread; everything that touches bound collections is marshalled
/// through <see cref="IUiDispatcher"/>.
/// </summary>
public sealed partial class ResultsViewModel : ObservableObject, IExecutionObserver
{
    private readonly IUiDispatcher _ui;
    private readonly IDialogService _dialogs;
    private readonly Func<int> _maxRows;
    private readonly Func<int> _maxCellLength;
    private int _resultSetCounter;
    private int _lineOffset;

    public ResultsViewModel(IUiDispatcher ui, IDialogService dialogs, Func<int> maxRows, Func<int> maxCellLength, Action<int> navigateToLine)
    {
        _ui = ui;
        _dialogs = dialogs;
        _maxRows = maxRows;
        _maxCellLength = maxCellLength;
        Messages = new MessagesPageViewModel(navigateToLine);
        Pages.Add(Messages);
    }

    public ObservableCollection<ResultsPage> Pages { get; } = [];

    public MessagesPageViewModel Messages { get; }

    [ObservableProperty]
    private ResultsPage? _selectedPage;

    public IEnumerable<ResultSetViewModel> ResultSets => Pages.OfType<ResultSetViewModel>();

    /// <summary>UI thread. Clears previous results; <paramref name="lineOffset"/> maps message lines to editor lines when running a selection.</summary>
    public void Begin(int lineOffset)
    {
        _lineOffset = lineOffset;
        _resultSetCounter = 0;
        for (int i = Pages.Count - 1; i >= 0; i--)
        {
            if (Pages[i] is ResultSetViewModel rs)
            {
                rs.Release();
                Pages.RemoveAt(i);
            }
        }

        Messages.Clear();
        SelectedPage = Messages;
    }

    /// <summary>UI thread. Adds the closing summary and picks the page to show.</summary>
    public void Complete(string summary, bool hasErrors)
    {
        // Posted (not run inline) so it lands after any rows/messages still queued from the executor thread.
        _ui.Post(() =>
        {
            Messages.Add(new ExecutionMessage(MessageKind.Info, summary), _lineOffset);
            if (hasErrors || !ResultSets.Any())
            {
                SelectedPage = Messages;
            }
        });
    }

    public void AddMessage(ExecutionMessage message) => _ui.Post(() => Messages.Add(message, _lineOffset));

    IResultSink IExecutionObserver.OnResultSetStarted(ResultSetSchema schema)
    {
        int index = Interlocked.Increment(ref _resultSetCounter);
        var resultSet = new ResultSetViewModel(index, schema, _maxRows(), _maxCellLength(), _ui, this);
        _ui.Post(() =>
        {
            Pages.Insert(Pages.Count - 1, resultSet); // Messages stays last
            if (index == 1)
            {
                SelectedPage = resultSet;
            }
        });
        return resultSet;
    }

    void IExecutionObserver.OnMessage(ExecutionMessage message) => AddMessage(message);

    [RelayCommand]
    private async Task ExportAsync(ResultSetViewModel? resultSet)
    {
        resultSet ??= SelectedPage as ResultSetViewModel ?? ResultSets.FirstOrDefault();
        if (resultSet is null)
        {
            return;
        }

        var path = _dialogs.PickSaveLocation("Export results", $"Result {resultSet.Index}.csv", DialogService.CsvFilter);
        if (path is null)
        {
            return;
        }

        try
        {
            await resultSet.ExportCsvAsync(path);
            var note = resultSet.IsTruncated
                ? $" Only the first {resultSet.RowCount:N0} rows were buffered; use \"Execute to CSV\" to export everything."
                : "";
            Messages.Add(new ExecutionMessage(MessageKind.Info, $"Exported {resultSet.RowCount:N0} rows to {path}.{note}"), 0);
        }
        catch (IOException ex)
        {
            _dialogs.ShowError($"Export failed: {ex.Message}");
        }
    }
}

/// <summary>
/// One result set. The executor thread calls <see cref="AddRow"/> for every row; rows are
/// collected into batches and handed to the UI thread, where they are appended to
/// <see cref="Rows"/> and the grid is refreshed at most once per dispatcher idle cycle.
/// </summary>
public sealed partial class ResultSetViewModel : ResultsPage, IResultSink
{
    private const int BatchSize = 2_000;
    private static readonly long FlushIntervalTicks = Stopwatch.Frequency / 8; // 125 ms

    private readonly IUiDispatcher _ui;
    private readonly int _maxRows;

    // Executor-thread state
    private List<object?[]> _pending = new(256);
    private long _accepted;
    private long _lastFlush = Stopwatch.GetTimestamp();

    // UI-thread state
    private bool _refreshQueued;

    public ResultSetViewModel(int index, ResultSetSchema schema, int maxRows, int maxCellLength, IUiDispatcher ui, ResultsViewModel owner)
    {
        Index = index;
        Columns = schema.Columns;
        MaxCellLength = maxCellLength;
        Owner = owner;
        _ui = ui;
        _maxRows = maxRows;
        UpdateHeader();
    }

    public int Index { get; }

    public IReadOnlyList<ResultColumn> Columns { get; }

    public int MaxCellLength { get; }

    public ResultsViewModel Owner { get; }

    public RowList Rows { get; } = new();

    [ObservableProperty]
    private int _rowCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSort))]
    private bool _isComplete;

    [ObservableProperty]
    private bool _isTruncated;

    [ObservableProperty]
    private long _totalRows;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSort))]
    private bool _isSorting;

    public bool CanSort => IsComplete && !IsSorting;

    public string StatusText =>
        !IsComplete ? $"{RowCount:N0} rows…"
        : IsTruncated ? $"Showing first {RowCount:N0} of {TotalRows:N0} rows (MaxRowsPerResultSet in settings)"
        : $"{RowCount:N0} rows";

    partial void OnRowCountChanged(int value) => UpdateHeader();

    partial void OnIsCompleteChanged(bool value) => UpdateHeader();

    // ---------- IResultSink: executor thread ----------

    public bool AddRow(object?[] values)
    {
        _pending.Add(values);
        _accepted++;

        if (_pending.Count >= BatchSize || Stopwatch.GetTimestamp() - _lastFlush > FlushIntervalTicks)
        {
            Flush();
        }

        return _maxRows <= 0 || _accepted < _maxRows;
    }

    public void Complete(long totalRows, bool truncated)
    {
        Flush();
        _ui.Post(() =>
        {
            TotalRows = totalRows;
            IsTruncated = truncated;
            IsComplete = true;
            RefreshGrid();
        });
    }

    private void Flush()
    {
        _lastFlush = Stopwatch.GetTimestamp();
        if (_pending.Count == 0)
        {
            return;
        }

        var batch = _pending;
        _pending = new List<object?[]>(Math.Min(batch.Count * 2, BatchSize));
        _ui.Post(() => AppendBatch(batch));
    }

    // ---------- UI thread ----------

    private void AppendBatch(List<object?[]> batch)
    {
        Rows.AddRange(batch);
        if (!_refreshQueued)
        {
            // Coalesce: however many batches arrive, the grid resets once when the dispatcher goes idle.
            _refreshQueued = true;
            _ui.Post(RefreshGrid, lowPriority: true);
        }
    }

    private void RefreshGrid()
    {
        _refreshQueued = false;
        if (RowCount != Rows.Count)
        {
            RowCount = Rows.Count;
            Rows.NotifyReset();
        }

        OnPropertyChanged(nameof(StatusText));
    }

    public async Task SortAsync(int column, bool ascending)
    {
        if (!CanSort || column < 0 || column >= Columns.Count)
        {
            return;
        }

        IsSorting = true;
        try
        {
            var snapshot = Rows.Snapshot();
            var sorted = await Task.Run(() => RowSorter.Sort(snapshot, column, ascending));
            Rows.ReplaceAll(sorted);
        }
        finally
        {
            IsSorting = false;
        }
    }

    public Task ExportCsvAsync(string path)
    {
        var snapshot = Rows.Snapshot();
        var headers = Columns.Select(c => c.Name).ToArray();
        return Task.Run(() =>
        {
            using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), bufferSize: 1 << 16);
            var csv = new CsvWriter(writer);
            csv.WriteFields(headers);
            foreach (var row in snapshot)
            {
                csv.WriteValues(row);
            }
        });
    }

    /// <summary>Drops row references so a closed result set is collectable immediately.</summary>
    internal void Release() => Rows.Clear();

    private void UpdateHeader() =>
        Header = IsComplete || RowCount > 0 ? $"Result {Index}  ({RowCount:N0})" : $"Result {Index}";
}

public sealed record MessageItem(MessageKind Kind, string Text, int? EditorLine)
{
    public bool IsError => Kind == MessageKind.Error;

    public bool IsWarning => Kind == MessageKind.Warning;

    public bool CanNavigate => EditorLine is not null;
}

public sealed partial class MessagesPageViewModel : ResultsPage
{
    private readonly Action<int> _navigateToLine;
    private int _errorCount;

    public MessagesPageViewModel(Action<int> navigateToLine)
    {
        _navigateToLine = navigateToLine;
        Header = "Messages";
    }

    public ObservableCollection<MessageItem> Items { get; } = [];

    public void Add(ExecutionMessage message, int lineOffset)
    {
        int? line = message.Line is { } l ? l + lineOffset : null;
        Items.Add(new MessageItem(message.Kind, message.Text, line));
        if (message.Kind == MessageKind.Error)
        {
            _errorCount++;
            Header = $"Messages ({_errorCount} error{(_errorCount == 1 ? "" : "s")})";
        }
    }

    public void Clear()
    {
        Items.Clear();
        _errorCount = 0;
        Header = "Messages";
    }

    [RelayCommand]
    private void Navigate(MessageItem? item)
    {
        if (item?.EditorLine is { } line)
        {
            _navigateToLine(line);
        }
    }

    public string AllText()
    {
        var sb = new StringBuilder();
        foreach (var item in Items)
        {
            sb.AppendLine(item.Text);
        }

        return sb.ToString();
    }
}
