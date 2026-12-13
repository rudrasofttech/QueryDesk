using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.AvalonEdit.Document;
using QueryDesk.Core.Export;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Services;
using QueryDesk.Core.Storage;
using QueryDesk.Services;

namespace QueryDesk.ViewModels;

/// <summary>Creates documents with their dependencies (keeps the DI container out of view models).</summary>
public sealed class QueryDocumentFactory
{
    private readonly ConnectionService _connections;
    private readonly SettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly IUiDispatcher _ui;
    private readonly EditorPreferences _editor;
    private readonly ScratchFiles _scratchFiles;

    public QueryDocumentFactory(
        ConnectionService connections,
        SettingsService settings,
        IDialogService dialogs,
        IUiDispatcher ui,
        EditorPreferences editor,
        ScratchFiles scratchFiles)
    {
        _connections = connections;
        _settings = settings;
        _dialogs = dialogs;
        _ui = ui;
        _editor = editor;
        _scratchFiles = scratchFiles;
    }

    public async Task<QueryDocumentViewModel> CreateTemporaryAsync(
        string? text = null,
        Guid? connectionId = null,
        string? database = null,
        CancellationToken cancellationToken = default)
    {
        var filePath = await _scratchFiles.CreateNextFreeAsync(cancellationToken);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var initialText = text ?? "";
        if (initialText.Length > 0)
        {
            await TextFile.WriteAtomicAsync(filePath, initialText, encoding, cancellationToken);
        }

        return new QueryDocumentViewModel(
            _connections,
            _settings,
            _dialogs,
            _ui,
            _editor,
            Path.GetFileName(filePath),
            initialText,
            filePath,
            encoding,
            connectionId,
            database,
            isTemporary: true,
            startDirty: false);
    }

    /// <param name="startDirty">True for text restored from workspace.json that was never saved to its file.</param>
    public QueryDocumentViewModel Create(
        string? text = null,
        string? filePath = null,
        Encoding? encoding = null,
        Guid? connectionId = null,
        string? database = null,
        bool isTemporary = false,
        bool startDirty = false)
    {
        var title = filePath is null ? "Query" : Path.GetFileName(filePath);
        return new QueryDocumentViewModel(
            _connections,
            _settings,
            _dialogs,
            _ui,
            _editor,
            title,
            text,
            filePath,
            encoding,
            connectionId,
            database,
            isTemporary,
            startDirty);
    }
}

/// <summary>
/// One query tab: editor text (an AvalonEdit <see cref="TextDocument"/> — the text model, not a
/// control, so the view model stays testable), its connection/session, and its results.
/// The session is opened lazily on first execution, so restoring 20 tabs at startup opens
/// zero connections.
/// </summary>
public sealed partial class QueryDocumentViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly TimeSpan AutosaveDelay = TimeSpan.FromSeconds(1);

    private readonly ConnectionService _connections;
    private readonly SettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly string _untitledName;
    private readonly DispatcherTimer? _autosaveTimer;
    private Encoding _encoding;
    private IQuerySession? _session;
    private CancellationTokenSource? _executionCts;
    private bool _syncingDatabase;
    private bool _hasUnsavedRestoredText;
    private bool _hasPendingAutosave;
    private bool _autosaving;
    private string? _lastKnownContentHash;

    public QueryDocumentViewModel(
        ConnectionService connections,
        SettingsService settings,
        IDialogService dialogs,
        IUiDispatcher ui,
        EditorPreferences editor,
        string untitledName,
        string? text,
        string? filePath,
        Encoding? encoding,
        Guid? connectionId,
        string? database,
        bool isTemporary,
        bool startDirty = false)
    {
        _connections = connections;
        _settings = settings;
        _dialogs = dialogs;
        _untitledName = untitledName;
        _encoding = encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Editor = editor;
        IsTemporary = isTemporary;

        Document = new TextDocument(text ?? "");
        _lastKnownContentHash = TextFile.HashText(Document.Text);
        Document.UndoStack.ClearAll();
        Document.UndoStack.MarkAsOriginalFile();
        _hasUnsavedRestoredText = startDirty;
        Document.UndoStack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UndoStack.IsOriginalFile))
            {
                IsDirty = _hasUnsavedRestoredText || !Document.UndoStack.IsOriginalFile;
            }
        };
        Document.Changed += OnDocumentChanged;

        if (IsTemporary)
        {
            _autosaveTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = AutosaveDelay,
            };
            _autosaveTimer.Tick += OnAutosaveTick;
        }

        Results = new ResultsViewModel(
            ui,
            dialogs,
            () => _settings.Current.MaxRowsPerResultSet,
            () => _settings.Current.MaxCellDisplayLength,
            line => NavigateToLineRequested?.Invoke(this, line));

        FilePath = filePath;
        IsDirty = startDirty;
        ConnectionId = connectionId is { } id && connections.Find(id) is not null ? id : null;
        if (database is not null)
        {
            _syncingDatabase = true;
            if (!Databases.Contains(database))
            {
                Databases.Add(database);
            }

            Database = database;
            _syncingDatabase = false;
        }

        _connections.ConnectionStateChanged += OnConnectionStateChanged;
    }

    public TextDocument Document { get; }

    public EditorPreferences Editor { get; }

    public ResultsViewModel Results { get; }

    public ObservableCollection<string> Databases { get; } = [];

    public event EventHandler<int>? NavigateToLineRequested;

    public event EventHandler? Saved;

    public int SelectionStart { get; set; }

    public int SelectionLength { get; set; }

    public (int Caret, double VerticalOffset, double HorizontalOffset) ViewState { get; set; }

    [ObservableProperty]
    private int _caretLine = 1;

    [ObservableProperty]
    private int _caretColumn = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(ToolTip), nameof(LanguageId))]
    private string? _filePath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private bool _isDirty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private bool _isTemporary;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Profile), nameof(ConnectionLabel), nameof(LanguageId))]
    [NotifyCanExecuteChangedFor(nameof(ExecuteCommand))]
    private Guid? _connectionId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatabaseSelection))]
    private string? _database;

    /// <summary>
    /// What the database ComboBox binds to. Ignores the null a ComboBox writes back while its
    /// ItemsSource is being swapped (switching tabs), which would otherwise wipe the tab's database.
    /// </summary>
    public string? DatabaseSelection
    {
        get => Database;
        set
        {
            if (value is not null)
            {
                Database = value;
            }
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExecuteCommand), nameof(StopCommand))]
    private bool _isExecuting;

    [ObservableProperty]
    private string _elapsedText = "";

    [ObservableProperty]
    private string _executionStatus = "";

    [ObservableProperty]
    private bool _isLoadingDatabases;

    public string Title => (FilePath is null ? _untitledName : Path.GetFileName(FilePath)) + (!IsTemporary && IsDirty ? " ●" : "");

    public string ToolTip => FilePath ?? _untitledName;

    public ConnectionProfile? Profile => ConnectionId is { } id ? _connections.Find(id) : null;

    public string ConnectionLabel =>
        Profile is { } p
            ? _connections.GetOpen(p.Id) is { } open ? $"{p.DisplayName} · {open.Server.ProductVersion}" : p.DisplayName
            : "No connection";

    public string LanguageId => Profile is { } p && _connections.Providers.TryGet(p.ProviderId, out var provider) ? provider.LanguageId : "tsql";

    public bool IsTemporaryAndEmpty => IsTemporary && Document.TextLength == 0;

    public string? LastKnownContentHash => _lastKnownContentHash;

    public bool HasPendingAutosave => _hasPendingAutosave;

    partial void OnConnectionIdChanged(Guid? value)
    {
        _ = CloseSessionAsync();
        _syncingDatabase = true;
        Databases.Clear();
        Database = Profile?.Database;
        if (Database is not null)
        {
            Databases.Add(Database);
        }

        _syncingDatabase = false;
    }

    partial void OnDatabaseChanged(string? value)
    {
        if (_syncingDatabase || value is null || _session is null || IsExecuting)
        {
            return;
        }

        _ = ChangeSessionDatabaseAsync(value);
    }

    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (!IsTemporary)
        {
            return;
        }

        _hasPendingAutosave = true;
        if (_autosaveTimer is not null)
        {
            _autosaveTimer.Stop();
            _autosaveTimer.Start();
        }
    }

    private async void OnAutosaveTick(object? sender, EventArgs e)
    {
        _autosaveTimer?.Stop();
        try
        {
            await AutosaveTemporaryAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExecutionStatus = $"Autosave paused: {ex.Message}";
        }
    }

    public async Task FlushPendingAutosaveAsync()
    {
        if (!IsTemporary)
        {
            return;
        }

        _autosaveTimer?.Stop();
        if (_hasPendingAutosave)
        {
            await AutosaveTemporaryAsync();
        }
    }

    private async Task AutosaveTemporaryAsync()
    {
        if (!IsTemporary || FilePath is null || _autosaving)
        {
            return;
        }

        var currentHash = TextFile.HashText(Document.Text);
        if (string.Equals(currentHash, _lastKnownContentHash, StringComparison.Ordinal))
        {
            _hasPendingAutosave = false;
            return;
        }

        var diskHash = await TextFile.TryHashFileAsync(FilePath);
        if (_lastKnownContentHash is not null &&
            diskHash is not null &&
            !string.Equals(diskHash, _lastKnownContentHash, StringComparison.Ordinal))
        {
            return;
        }

        _autosaving = true;
        try
        {
            await TextFile.WriteAtomicAsync(FilePath, Document.Text, _encoding);
            _lastKnownContentHash = currentHash;
            _hasPendingAutosave = false;
            _hasUnsavedRestoredText = false;
            Document.UndoStack.MarkAsOriginalFile();
            IsDirty = false;
        }
        finally
        {
            _autosaving = false;
        }
    }

    private async Task ChangeSessionDatabaseAsync(string database)
    {
        try
        {
            await _session!.ChangeDatabaseAsync(database, CancellationToken.None);
            ExecutionStatus = "";
        }
        catch (Exception ex)
        {
            ExecutionStatus = $"Could not switch database: {ex.Message}";
            SyncDatabaseFromSession();
        }
    }

    [RelayCommand]
    private async Task LoadDatabasesAsync()
    {
        if (Profile is not { } profile || IsLoadingDatabases)
        {
            return;
        }

        IsLoadingDatabases = true;
        try
        {
            var connection = await _connections.ConnectAsync(profile.Id);
            var names = await _connections.GetProvider(profile).Explorer.GetDatabasesAsync(connection, CancellationToken.None);
            var current = Database;
            _syncingDatabase = true;
            Databases.Clear();
            foreach (var name in names)
            {
                Databases.Add(name);
            }

            if (current is not null && !Databases.Contains(current))
            {
                Databases.Insert(0, current);
            }

            Database = current;
            OnPropertyChanged(nameof(ConnectionLabel));
        }
        catch (Exception ex)
        {
            ExecutionStatus = ex.Message;
        }
        finally
        {
            _syncingDatabase = false;
            IsLoadingDatabases = false;
        }
    }

    private bool CanExecute() => !IsExecuting && ConnectionId is not null;

    [RelayCommand(CanExecute = nameof(CanExecute))]
    private Task ExecuteAsync() => RunAsync(csvPath: null);

    public async Task ExecuteToCsvAsync()
    {
        if (!CanExecute())
        {
            return;
        }

        var path = _dialogs.PickSaveLocation("Execute to CSV", "results.csv", DialogService.CsvFilter);
        if (path is not null)
        {
            await RunAsync(path);
        }
    }

    [RelayCommand(CanExecute = nameof(IsExecuting))]
    private void Stop() => _executionCts?.Cancel();

    private async Task RunAsync(string? csvPath)
    {
        if (Profile is not { } profile)
        {
            ExecutionStatus = "Choose a connection first.";
            return;
        }

        var (script, lineOffset) = GetScriptToExecute();
        if (string.IsNullOrWhiteSpace(script))
        {
            return;
        }

        IsExecuting = true;
        Results.Begin(lineOffset);
        ExecutionStatus = "Executing…";
        var stopwatch = Stopwatch.StartNew();
        using var cts = _executionCts = new CancellationTokenSource();
        using var tickerCts = new CancellationTokenSource();
        var ticker = RunElapsedTickerAsync(stopwatch, tickerCts.Token);

        CsvExportObserver? csv = null;
        try
        {
            var session = await EnsureSessionAsync(profile, cts.Token);
            var provider = _connections.GetProvider(profile);
            IExecutionObserver observer = csvPath is null ? Results : csv = new CsvExportObserver(csvPath, Results);
            var options = new ExecutionOptions(_settings.Current.CommandTimeoutSeconds);

            // Task.Run guarantees no driver work (even synchronously completing reads) runs on the UI thread.
            var summary = await Task.Run(
                () => provider.Executor.ExecuteAsync(session, script, observer, options, cts.Token),
                CancellationToken.None);

            var elapsed = FormatElapsed(summary.Elapsed);
            ExecutionStatus = summary.ErrorCount > 0
                ? $"Completed with {summary.ErrorCount} error(s) · {elapsed}"
                : $"Completed · {summary.RowCount:N0} row(s) · {elapsed}";
            Results.Complete($"Completion time: {DateTime.Now:yyyy-MM-ddTHH:mm:ss}  ·  Elapsed: {elapsed}", summary.ErrorCount > 0);
        }
        catch (OperationCanceledException)
        {
            ExecutionStatus = $"Cancelled · {FormatElapsed(stopwatch.Elapsed)}";
            Results.AddMessage(new ExecutionMessage(MessageKind.Warning, "Query was cancelled by user."));
            Results.Complete($"Elapsed: {FormatElapsed(stopwatch.Elapsed)}", hasErrors: false);
        }
        catch (Exception ex)
        {
            ExecutionStatus = "Failed";
            Results.AddMessage(new ExecutionMessage(MessageKind.Error, ex.Message));
            Results.Complete($"Elapsed: {FormatElapsed(stopwatch.Elapsed)}", hasErrors: true);
        }
        finally
        {
            csv?.Dispose();
            tickerCts.Cancel();
            await ticker;
            ElapsedText = FormatElapsed(stopwatch.Elapsed);
            _executionCts = null;
            IsExecuting = false;
            SyncDatabaseFromSession();
            OnPropertyChanged(nameof(ConnectionLabel));
        }
    }

    /// <summary>The selection if there is one, else the whole document; plus the line offset for error navigation.</summary>
    public (string Script, int LineOffset) GetScriptToExecute()
    {
        int start = Math.Clamp(SelectionStart, 0, Document.TextLength);
        int length = Math.Clamp(SelectionLength, 0, Document.TextLength - start);
        if (length > 0)
        {
            int offset = Document.GetLineByOffset(start).LineNumber - 1;
            return (Document.GetText(start, length), offset);
        }

        return (Document.Text, 0);
    }

    private async Task<IQuerySession> EnsureSessionAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (_session is not null)
        {
            return _session;
        }

        var connection = await _connections.ConnectAsync(profile.Id, cancellationToken);
        _session = await connection.OpenSessionAsync(Database ?? profile.Database, cancellationToken);
        SyncDatabaseFromSession();
        return _session;
    }

    private void SyncDatabaseFromSession()
    {
        if (_session?.CurrentDatabase is not { } current)
        {
            return;
        }

        _syncingDatabase = true;
        if (!Databases.Contains(current))
        {
            Databases.Add(current);
        }

        Database = current;
        _syncingDatabase = false;
    }

    private async Task RunElapsedTickerAsync(Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        // PeriodicTimer resumes on the UI context, so updating a bound property here is safe.
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                ElapsedText = FormatElapsed(stopwatch.Elapsed);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static string FormatElapsed(TimeSpan elapsed) =>
        elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss")
        : elapsed.TotalMinutes >= 1 ? elapsed.ToString(@"m\:ss\.f")
        : $"{elapsed.TotalSeconds:0.000} s";

    // ---------- Files ----------

    /// <returns>False if the user cancelled the Save As dialog.</returns>
    public async Task<bool> SaveAsync(bool saveAs = false)
    {
        var promote = IsTemporary && !saveAs;
        var shouldSaveAs = saveAs || promote;
        var oldPath = FilePath;
        var path = FilePath;

        if (path is null || shouldSaveAs)
        {
            path = _dialogs.PickSaveLocation(
                "Save script",
                (FilePath is null ? _untitledName : Path.GetFileName(FilePath)) + (FilePath is null ? ".sql" : ""),
                DialogService.SqlFilter);
            if (path is null)
            {
                return false;
            }
        }

        await TextFile.WriteAtomicAsync(path, Document.Text, _encoding);
        _lastKnownContentHash = TextFile.HashText(Document.Text);

        if (IsTemporary)
        {
            if (oldPath is not null && !string.Equals(Path.GetFullPath(oldPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Delete(oldPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            IsTemporary = false;
        }

        FilePath = path;
        _hasUnsavedRestoredText = false;
        _hasPendingAutosave = false;
        Document.UndoStack.MarkAsOriginalFile();
        IsDirty = false;
        Saved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public static async Task<(string Text, Encoding Encoding)> ReadFileAsync(string path)
    {
        var read = await TextFile.ReadAsync(path);
        return (read.Text, read.Encoding);
    }

    // ---------- Lifetime ----------

    private void OnConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        if (e.ProfileId != ConnectionId)
        {
            return;
        }

        if (!e.IsConnected)
        {
            _executionCts?.Cancel();
            _ = CloseSessionAsync();
        }

        OnPropertyChanged(nameof(ConnectionLabel));
    }

    private async Task CloseSessionAsync()
    {
        var session = _session;
        _session = null;
        if (session is not null)
        {
            try
            {
                await session.DisposeAsync();
            }
            catch (Exception)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _connections.ConnectionStateChanged -= OnConnectionStateChanged;
        Document.Changed -= OnDocumentChanged;
        if (_autosaveTimer is not null)
        {
            _autosaveTimer.Stop();
            _autosaveTimer.Tick -= OnAutosaveTick;
        }

        _executionCts?.Cancel();
        Results.Begin(0);
        await CloseSessionAsync();
    }
}
