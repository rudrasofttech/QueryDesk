using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QueryDesk.Core.Models;
using QueryDesk.Core.Services;
using QueryDesk.Core.Storage;
using QueryDesk.Services;
using ThemeMode = QueryDesk.Core.Storage.ThemeMode;

namespace QueryDesk.ViewModels;

/// <summary>
/// Shell: owns the open documents, routes global commands (keyboard, palette, toolbar) and
/// persists the workspace. Panels (connections, explorer, quick pick) are separate view models.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly ConnectionService _connections;
    private readonly SettingsService _settings;
    private readonly JsonFileStore<WorkspaceState> _workspaceStore;
    private readonly QueryDocumentFactory _documents;
    private readonly ScratchFiles _scratchFiles;
    private readonly IDialogService _dialogs;
    private readonly ThemeService _theme;
    private readonly EditorPreferences _editorPreferences;
    private IReadOnlyList<QuickPickItem>? _paletteItems;
    private bool _scratchCleanupStarted;

    public MainViewModel(
        ConnectionService connections,
        SettingsService settings,
        JsonFileStore<WorkspaceState> workspaceStore,
        QueryDocumentFactory documents,
        ScratchFiles scratchFiles,
        ConnectionsViewModel connectionsPanel,
        ExplorerViewModel explorer,
        QuickPickViewModel quickPick,
        IDialogService dialogs,
        ThemeService theme,
        EditorPreferences editorPreferences)
    {
        _connections = connections;
        _settings = settings;
        _workspaceStore = workspaceStore;
        _documents = documents;
        _scratchFiles = scratchFiles;
        _dialogs = dialogs;
        _theme = theme;
        _editorPreferences = editorPreferences;
        Connections = connectionsPanel;
        Explorer = explorer;
        QuickPick = quickPick;

        Explorer.ScriptRequested += (_, request) => _ = OpenScriptAsync(request.Script, request.ConnectionId, request.Database);
        Connections.NewQueryRequested += (_, id) => _ = OpenScriptAsync("", id, null);
        _settings.Changed += (_, _) => ApplySettings();
        _connections.ConnectionStateChanged += (_, _) => OnPropertyChanged(nameof(ConnectionStatus));
        Documents.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasDocuments));
    }

    public ConnectionsViewModel Connections { get; }

    public ExplorerViewModel Explorer { get; }

    public QuickPickViewModel QuickPick { get; }

    public ObservableCollection<QueryDocumentViewModel> Documents { get; } = [];

    public WorkspaceState Layout { get; private set; } = new();

    public bool HasDocuments => Documents.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionStatus))]
    private QueryDocumentViewModel? _activeDocument;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _resultsVisible = true;

    public string ConnectionStatus => ActiveDocument?.ConnectionLabel ?? "";

    public bool IsDarkTheme => _theme.IsDark;

    partial void OnActiveDocumentChanged(QueryDocumentViewModel? oldValue, QueryDocumentViewModel? newValue)
    {
        if (oldValue is not null)
        {
            _ = FlushAutosaveAsync(oldValue);
        }
    }

    public async Task InitializeAsync(string[] args)
    {
        var settingsTask = _settings.LoadAsync();
        var connectionsTask = _connections.LoadAsync();
        var workspaceTask = _workspaceStore.LoadAsync();
        await Task.WhenAll(settingsTask, connectionsTask, workspaceTask);

        var problems = new[] { settingsTask.Result, connectionsTask.Result, workspaceTask.Result.Error }.Where(e => e is not null);
        StatusMessage = string.Join("  ", problems);

        ApplySettings();
        Layout = workspaceTask.Result.Value;
        ResultsVisible = Layout.ResultsVisible;

        if (_settings.Current.RestoreWorkspace)
        {
            await RestoreTabsAsync(Layout);
        }

        foreach (var path in args.Where(File.Exists))
        {
            await OpenFileAsync(path);
        }

        if (Documents.Count == 0)
        {
            await NewQuery();
        }
    }

    public void StartBackgroundScratchCleanup()
    {
        if (_scratchCleanupStarted)
        {
            return;
        }

        _scratchCleanupStarted = true;
        var openPaths = Documents.Select(d => d.FilePath).ToArray();
        var retentionDays = _settings.Current.ScratchRetentionDays;
        _ = Task.Run(() => _scratchFiles.CleanupAsync(openPaths, retentionDays));
    }

    private async Task RestoreTabsAsync(WorkspaceState state)
    {
        foreach (var tab in state.Tabs)
        {
            try
            {
                var fileExists = tab.FilePath is { } p && File.Exists(p);
                var action = WorkspaceMigration.Decide(state.Version, tab, fileExists);

                QueryDocumentViewModel? document = action switch
                {
                    WorkspaceRestoreAction.OpenPermanentFromDisk => await CreatePermanentFromDiskAsync(tab),
                    WorkspaceRestoreAction.OpenPermanentWithUnsavedText => await CreatePermanentWithUnsavedTextAsync(tab),
                    WorkspaceRestoreAction.OpenTemporaryFromDisk => await CreateTemporaryFromDiskAsync(tab),
                    WorkspaceRestoreAction.MigrateUntitledToTemporary => await CreateMigratedTemporaryAsync(tab),
                    _ => null,
                };

                if (document is not null)
                {
                    AddDocument(document, activate: false);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (Documents.Count > 0)
        {
            ActiveDocument = Documents[Math.Clamp(state.ActiveTabIndex, 0, Documents.Count - 1)];
        }
    }

    public async Task ShutdownAsync()
    {
        foreach (var document in Documents)
        {
            await document.FlushPendingAutosaveAsync();
        }

        Layout.Tabs = Documents.Select(d => new WorkspaceTab
        {
            FilePath = d.FilePath,
            IsTemporary = d.IsTemporary,
            UnsavedText = !d.IsTemporary && d.IsDirty ? (d.Document.TextLength > 0 || d.FilePath is not null ? d.Document.Text : null) : null,
            ConnectionId = d.ConnectionId,
            Database = d.Database,
        }).Where(t => t.FilePath is not null || t.UnsavedText is not null).ToList();

        Layout.Version = 2;
        Layout.ActiveTabIndex = ActiveDocument is null ? 0 : Math.Max(0, Documents.IndexOf(ActiveDocument));
        Layout.ResultsVisible = ResultsVisible;

        try
        {
            await _workspaceStore.SaveAsync(Layout);
        }
        catch (IOException)
        {
        }

        foreach (var document in Documents)
        {
            await document.DisposeAsync();
        }

        await _connections.DisposeAsync();
    }

    private void ApplySettings()
    {
        _theme.Apply(_settings.Current.Theme);
        _editorPreferences.Apply(_settings.Current);
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    private void AddDocument(QueryDocumentViewModel document, bool activate = true)
    {
        document.Saved += OnDocumentSaved;
        document.PropertyChanged += (_, e) =>
        {
            if (ReferenceEquals(document, ActiveDocument) && e.PropertyName == nameof(QueryDocumentViewModel.ConnectionLabel))
            {
                OnPropertyChanged(nameof(ConnectionStatus));
            }
        };

        Documents.Add(document);
        if (activate)
        {
            ActiveDocument = document;
        }
    }

    /// <summary>Opens a temporary tab backed by a scratch file.</summary>
    public async Task OpenScriptAsync(string script, Guid? connectionId, string? database)
    {
        var document = await _documents.CreateTemporaryAsync(
            script,
            connectionId: connectionId ?? DefaultConnectionId(),
            database: database);
        AddDocument(document);
    }

    /// <summary>New tabs inherit the connection of the current tab, else the explorer selection, else the first connected server.</summary>
    private Guid? DefaultConnectionId() =>
        ActiveDocument?.ConnectionId
        ?? Explorer.SelectedConnectionId
        ?? _connections.OpenConnections.FirstOrDefault()?.Profile.Id
        ?? Connections.Selected?.Id;

    [RelayCommand]
    private Task NewQuery() =>
        OpenScriptAsync(
            "",
            DefaultConnectionId(),
            ActiveDocument?.ConnectionId is not null ? ActiveDocument.Database : Explorer.SelectedDatabase);

    [RelayCommand]
    private async Task OpenAsync()
    {
        foreach (var path in _dialogs.PickScriptsToOpen())
        {
            await OpenFileAsync(path);
        }
    }

    public async Task OpenFileAsync(string path)
    {
        var full = Path.GetFullPath(path);
        if (Documents.FirstOrDefault(d => string.Equals(d.FilePath, full, StringComparison.OrdinalIgnoreCase)) is { } open)
        {
            ActiveDocument = open;
            return;
        }

        try
        {
            var read = await TextFile.ReadAsync(full);

            var pristine = ActiveDocument is { IsTemporaryAndEmpty: true, IsExecuting: false } a ? a : null;
            AddDocument(_documents.Create(read.Text, full, read.Encoding, DefaultConnectionId(), ActiveDocument?.Database, isTemporary: false));
            if (pristine is not null)
            {
                await CloseDocumentAsync(pristine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError($"Could not open {Path.GetFileName(full)}: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (ActiveDocument is { } document)
        {
            await SaveDocumentAsync(document, saveAs: false);
        }
    }

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        if (ActiveDocument is { } document)
        {
            await SaveDocumentAsync(document, saveAs: true);
        }
    }

    private async Task<bool> SaveDocumentAsync(QueryDocumentViewModel document, bool saveAs)
    {
        try
        {
            return await document.SaveAsync(saveAs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError($"Could not save: {ex.Message}");
            return false;
        }
    }

    private async void OnDocumentSaved(object? sender, EventArgs e)
    {
        if (sender is QueryDocumentViewModel { FilePath: { } path } &&
            string.Equals(Path.GetFullPath(path), Path.GetFullPath(_settings.FilePath), StringComparison.OrdinalIgnoreCase))
        {
            var error = await _settings.LoadAsync();
            StatusMessage = error ?? "Settings applied.";
        }
    }

    [RelayCommand]
    private async Task CloseDocumentAsync(QueryDocumentViewModel? document)
    {
        document ??= ActiveDocument;
        if (document is null)
        {
            return;
        }

        if (document.IsTemporary)
        {
            await document.FlushPendingAutosaveAsync();
            if (document.FilePath is { } tempPath)
            {
                await _scratchFiles.DeleteIfEmptyOrWhitespaceAsync(tempPath);
            }
        }
        else if (document.IsDirty && !(document.FilePath is null && document.Document.TextLength == 0))
        {
            switch (_dialogs.AskSaveChanges(document.Title.TrimEnd(' ', '●')))
            {
                case SaveChangesChoice.Cancel:
                    return;
                case SaveChangesChoice.Save when !await SaveDocumentAsync(document, saveAs: false):
                    return;
            }
        }

        int index = Documents.IndexOf(document);
        Documents.Remove(document);
        document.Saved -= OnDocumentSaved;
        if (ReferenceEquals(ActiveDocument, document) || ActiveDocument is null)
        {
            ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Clamp(index - 1, 0, Documents.Count - 1)];
        }

        await document.DisposeAsync();
    }

    [RelayCommand]
    private async Task ExecuteAsync()
    {
        if (ActiveDocument is not { } document)
        {
            return;
        }

        if (document.ConnectionId is null)
        {
            ShowConnectionPicker("Select a connection to run this query", id =>
            {
                document.ConnectionId = id;
                document.ExecuteCommand.Execute(null);
            });
            return;
        }

        ResultsVisible = true;
        if (document.ExecuteCommand.CanExecute(null))
        {
            await document.ExecuteCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private async Task ExecuteToCsvAsync()
    {
        if (ActiveDocument is { } document)
        {
            ResultsVisible = true;
            await document.ExecuteToCsvAsync();
        }
    }

    [RelayCommand]
    private void Stop() => ActiveDocument?.StopCommand.Execute(null);

    [RelayCommand]
    private async Task ExportResultsAsync()
    {
        if (ActiveDocument is { } document)
        {
            await document.Results.ExportCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private void ToggleResults() => ResultsVisible = !ResultsVisible;

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        _settings.Current.Theme = _theme.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ApplySettings();
        await _settings.SaveAsync();
    }

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        await _settings.EnsureFileExistsAsync();
        await OpenFileAsync(_settings.FilePath);
    }

    [RelayCommand]
    private void RefreshExplorer()
    {
        if (Explorer.Selected is { } selected)
        {
            Explorer.RefreshCommand.Execute(selected);
        }
        else
        {
            Explorer.RefreshAll();
        }
    }

    [RelayCommand]
    private void Connect() =>
        ShowConnectionPicker("Connect to…", id =>
        {
            if (Connections.Items.FirstOrDefault(i => i.Id == id) is { } item)
            {
                _ = Connections.ConnectAsync(item);
            }
        });

    [RelayCommand]
    private void Disconnect()
    {
        var connected = Connections.Items.Where(i => i.IsConnected).ToList();
        if (connected.Count == 1)
        {
            _ = Connections.DisconnectAsync(connected[0]);
            return;
        }

        QuickPick.Show("Disconnect from…", connected
            .Select(i => new QuickPickItem(i.Name, i.Server, null, "●", () => _ = Connections.DisconnectAsync(i)))
            .ToList());
    }

    private void ShowConnectionPicker(string placeholder, Action<Guid> onPicked)
    {
        var items = Connections.Items
            .Select(i => new QuickPickItem(i.Name, i.Server, i.IsConnected ? "connected" : null, i.IsConnected ? "●" : "○", () => onPicked(i.Id)))
            .ToList();

        if (items.Count == 0)
        {
            Connections.NewCommand.Execute(null);
            StatusMessage = "Create a connection first.";
            return;
        }

        QuickPick.Show(placeholder, items);
    }

    // ---------- Command palette (Ctrl+Shift+P) ----------

    [RelayCommand]
    private void ShowCommandPalette()
    {
        _paletteItems ??= BuildPalette();
        QuickPick.Show("Type a command", _paletteItems);
    }

    private IReadOnlyList<QuickPickItem> BuildPalette()
    {
        QuickPickItem Item(string label, string? gesture, Action action) => new(label, null, gesture, ">", action);

        return
        [
            Item("Connection: Connect", null, () => ConnectCommand.Execute(null)),
            Item("Connection: Disconnect", null, () => DisconnectCommand.Execute(null)),
            Item("Connection: New Connection", null, () => Connections.NewCommand.Execute(null)),
            Item("File: New Query", "Ctrl+N", () => NewQueryCommand.Execute(null)),
            Item("File: Open Script…", "Ctrl+O", () => OpenCommand.Execute(null)),
            Item("File: Save", "Ctrl+S", () => SaveCommand.Execute(null)),
            Item("File: Save As…", "Ctrl+Shift+S", () => SaveAsCommand.Execute(null)),
            Item("File: Close Tab", "Ctrl+W", () => CloseDocumentCommand.Execute(null)),
            Item("Query: Execute Query", "F5", () => ExecuteCommand.Execute(null)),
            Item("Query: Execute to CSV…", null, () => ExecuteToCsvCommand.Execute(null)),
            Item("Query: Stop Execution", "Shift+F5", () => StopCommand.Execute(null)),
            Item("Results: Export Results to CSV…", "Ctrl+Shift+E", () => ExportResultsCommand.Execute(null)),
            Item("Results: Toggle Results Panel", "Ctrl+R", () => ToggleResultsCommand.Execute(null)),
            Item("Explorer: Refresh Explorer", null, () => RefreshExplorerCommand.Execute(null)),
            Item("Go: Quick Search Objects", "Ctrl+P", () => QuickSearchCommand.Execute(null)),
            Item("View: Toggle Dark/Light Theme", null, () => ToggleThemeCommand.Execute(null)),
            Item("Preferences: Open Settings (JSON)", null, () => OpenSettingsCommand.Execute(null)),
        ];
    }

    // ---------- Quick search (Ctrl+P) ----------

    /// <summary>
    /// Fuzzy search over tables, views, procedures and functions of the active tab's database.
    /// The object list is fetched on demand (one catalog query) — never preloaded.
    /// </summary>
    [RelayCommand]
    private async Task QuickSearchAsync()
    {
        var connectionId = ActiveDocument?.ConnectionId ?? Explorer.SelectedConnectionId;
        if (connectionId is not { } id || _connections.Find(id) is not { } profile)
        {
            ShowConnectionPicker("Select a connection to search", picked =>
            {
                if (ActiveDocument is { } doc)
                {
                    doc.ConnectionId = picked;
                }

                QuickSearchCommand.Execute(null);
            });
            return;
        }

        var database = ActiveDocument?.ConnectionId == id ? ActiveDocument.Database : Explorer.SelectedDatabase;
        await QuickPick.ShowAsync($"Search objects in {database ?? profile.DisplayName}", async ct =>
        {
            var connection = await _connections.ConnectAsync(id, ct);
            var provider = _connections.GetProvider(profile);
            var db = database ?? (await provider.Explorer.GetDatabasesAsync(connection, ct)).FirstOrDefault();
            if (db is null)
            {
                return [];
            }

            var objects = await provider.Explorer.GetSearchableObjectsAsync(connection, db, ct);
            return objects.Select(node => new QuickPickItem(
                node.QualifiedName,
                KindLabel(node),
                db,
                KindGlyph(node.Kind),
                () => _ = OpenFromSearchAsync(provider, connection, node, id, db))).ToList();
        });
    }

    /// <summary>Tables/views open as SELECT TOP (1000); procedures, functions and triggers open as ALTER for editing.</summary>
    private async Task OpenFromSearchAsync(Core.Providers.IDataProvider provider, Core.Providers.IServerConnection connection, ExplorerNode node, Guid connectionId, string database)
    {
        string script;
        if (node.Kind is ExplorerNodeKind.Table or ExplorerNodeKind.View)
        {
            script = provider.Explorer.BuildDefaultScript(node) ?? "";
        }
        else
        {
            try
            {
                script = await provider.Explorer.ScriptObjectAsync(connection, node, ScriptAction.Alter, CancellationToken.None);
            }
            catch (Exception ex)
            {
                script = $"-- Could not script {node.QualifiedName}: {ex.Message}\r\n";
            }
        }

        await OpenScriptAsync(script, connectionId, database);
    }

    private static string KindLabel(ExplorerNode node) => node.Kind switch
    {
        ExplorerNodeKind.Table => "table",
        ExplorerNodeKind.View => "view",
        ExplorerNodeKind.StoredProcedure => "procedure",
        ExplorerNodeKind.Function => node.Detail is { } d ? $"{d} function" : "function",
        ExplorerNodeKind.Trigger => node.Detail is { } t ? $"trigger {t}" : "trigger",
        _ => node.Kind.ToString().ToLowerInvariant(),
    };

    private static string KindGlyph(ExplorerNodeKind kind) => kind switch
    {
        ExplorerNodeKind.Table => "T",
        ExplorerNodeKind.View => "V",
        ExplorerNodeKind.StoredProcedure => "P",
        ExplorerNodeKind.Function => "F",
        ExplorerNodeKind.Trigger => "R",
        _ => "·",
    };

    private async Task<QueryDocumentViewModel?> CreatePermanentFromDiskAsync(WorkspaceTab tab)
    {
        if (tab.FilePath is null)
        {
            return null;
        }

        var read = await TextFile.ReadAsync(tab.FilePath);
        return _documents.Create(read.Text, tab.FilePath, read.Encoding, tab.ConnectionId, tab.Database, isTemporary: false);
    }

    private async Task<QueryDocumentViewModel?> CreateTemporaryFromDiskAsync(WorkspaceTab tab)
    {
        if (tab.FilePath is null)
        {
            return null;
        }

        var read = await TextFile.ReadAsync(tab.FilePath);
        return _documents.Create(read.Text, tab.FilePath, read.Encoding, tab.ConnectionId, tab.Database, isTemporary: true);
    }

    private async Task<QueryDocumentViewModel?> CreatePermanentWithUnsavedTextAsync(WorkspaceTab tab)
    {
        Encoding encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (tab.FilePath is { } path && File.Exists(path))
        {
            var read = await TextFile.ReadAsync(path);
            encoding = read.Encoding;
        }

        return _documents.Create(
            tab.UnsavedText ?? "",
            tab.FilePath,
            encoding,
            tab.ConnectionId,
            tab.Database,
            isTemporary: false,
            startDirty: tab.UnsavedText is not null);
    }

    private Task<QueryDocumentViewModel?> CreateMigratedTemporaryAsync(WorkspaceTab tab) =>
        string.IsNullOrEmpty(tab.UnsavedText)
            ? Task.FromResult<QueryDocumentViewModel?>(null)
            : CreateMigratedTemporaryCoreAsync(tab);

    private async Task<QueryDocumentViewModel?> CreateMigratedTemporaryCoreAsync(WorkspaceTab tab) =>
        await _documents.CreateTemporaryAsync(
            tab.UnsavedText,
            connectionId: tab.ConnectionId,
            database: tab.Database);

    private async Task FlushAutosaveAsync(QueryDocumentViewModel document)
    {
        try
        {
            await document.FlushPendingAutosaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Autosave paused: {ex.Message}";
        }
    }
}
