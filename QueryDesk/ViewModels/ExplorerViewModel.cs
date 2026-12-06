using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Services;
using QueryDesk.Services;

namespace QueryDesk.ViewModels;

public sealed record ScriptRequest(Guid ConnectionId, string? Database, string Script);

/// <summary>
/// Object Explorer. One root per connected server. Children are loaded the first time a
/// node is expanded (a "Loading…" placeholder child makes the expander visible until then),
/// and only that level is fetched.
/// </summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    private readonly ConnectionService _connections;
    private readonly IClipboardService _clipboard;

    public ExplorerViewModel(ConnectionService connections, IClipboardService clipboard)
    {
        _connections = connections;
        _clipboard = clipboard;
        _connections.ConnectionStateChanged += OnConnectionStateChanged;
    }

    public ObservableCollection<ExplorerItemViewModel> Roots { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanScriptSelected), nameof(CanScriptModule), nameof(CanScriptTable))]
    private ExplorerItemViewModel? _selected;

    /// <summary>Any "Script as" item applies (tables and programmable objects).</summary>
    public bool CanScriptSelected => Selected?.Node?.IsScriptable == true;

    /// <summary>ALTER / CREATE OR ALTER: views, procedures, functions, triggers.</summary>
    public bool CanScriptModule => Selected?.Node?.IsProgrammable == true;

    /// <summary>SELECT / INSERT / UPDATE / DELETE templates: tables.</summary>
    public bool CanScriptTable => Selected?.Node?.Kind == ExplorerNodeKind.Table;

    /// <summary>"New …" scripts for the selected node (shown at the top of the context menu).</summary>
    public IReadOnlyList<ObjectTemplate> NewObjectTemplates =>
        Selected is { IsPlaceholder: false } item
            ? item.Context.Provider.Explorer.GetNewObjectTemplates(item.Context.Connection, item.Node)
            : [];

    /// <summary>
    /// Opens a template in a new query tab. It connects to the template's own database when it names one
    /// (master for CREATE/DROP DATABASE), otherwise to the selected node's database. Nothing runs until F5.
    /// </summary>
    [RelayCommand]
    private void NewFromTemplate(ObjectTemplate? template)
    {
        if (template is null || Selected is not { IsPlaceholder: false } item)
        {
            return;
        }

        var database = template.Database ?? item.Node?.Database;
        ScriptRequested?.Invoke(this, new ScriptRequest(item.Context.Connection.Profile.Id, database, template.Script));
    }

    /// <summary>The shell opens a new query tab for these.</summary>
    public event EventHandler<ScriptRequest>? ScriptRequested;

    private void OnConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        var existing = Roots.FirstOrDefault(r => r.Context.Connection.Profile.Id == e.ProfileId);
        if (e.IsConnected && e.Connection is { } connection && existing is null)
        {
            var provider = _connections.GetProvider(connection.Profile);
            var root = ExplorerItemViewModel.CreateServer(new ExplorerContext(connection, provider));
            Roots.Add(root);
            root.IsExpanded = true;
            Selected = root;
        }
        else if (!e.IsConnected && existing is not null)
        {
            existing.CancelLoad();
            Roots.Remove(existing);
        }
    }

    /// <summary>Enter / double-click: open the node's default script (e.g. SELECT TOP 1000) or a query in its database.</summary>
    [RelayCommand]
    private void Open(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        if (item is null)
        {
            return;
        }

        var connectionId = item.Context.Connection.Profile.Id;
        var node = item.Node;
        if (node is null || node.Kind is ExplorerNodeKind.Database or ExplorerNodeKind.Folder)
        {
            ScriptRequested?.Invoke(this, new ScriptRequest(connectionId, node?.Database, ""));
            return;
        }

        if (item.Context.Provider.Explorer.BuildDefaultScript(node) is { } script)
        {
            ScriptRequested?.Invoke(this, new ScriptRequest(connectionId, node.Database, script));
        }
        else if (node.IsProgrammable)
        {
            _ = ScriptAsync(item, ScriptAction.Alter); // e.g. triggers: nothing to "run", so open for editing
        }
        else if (!item.IsExpanded && item.HasChildren)
        {
            item.IsExpanded = true;
        }
    }

    // ---------- Script as … (views, procedures, functions, triggers) ----------

    /// <summary>Alt+Enter: the most useful script for the object — ALTER for code, CREATE for tables.</summary>
    [RelayCommand]
    private Task ScriptAlterAsync(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        var action = item?.Node?.Kind == ExplorerNodeKind.Table ? ScriptAction.Create : ScriptAction.Alter;
        return ScriptAsync(item, action);
    }

    [RelayCommand]
    private Task ScriptCreateOrAlterAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.CreateOrAlter);

    [RelayCommand]
    private Task ScriptCreateAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Create);

    [RelayCommand]
    private Task ScriptDropAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Drop);

    [RelayCommand]
    private Task ScriptSelectAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Select);

    [RelayCommand]
    private Task ScriptInsertAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Insert);

    [RelayCommand]
    private Task ScriptUpdateAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Update);

    [RelayCommand]
    private Task ScriptDeleteAsync(ExplorerItemViewModel? item) => ScriptAsync(item ?? Selected, ScriptAction.Delete);

    private async Task ScriptAsync(ExplorerItemViewModel? item, ScriptAction action)
    {
        if (item?.Node is not { } node || !node.Supports(action))
        {
            return;
        }

        var connectionId = item.Context.Connection.Profile.Id;
        string script;
        try
        {
            script = await item.Context.Provider.Explorer.ScriptObjectAsync(item.Context.Connection, node, action, CancellationToken.None);
        }
        catch (Exception ex)
        {
            script = $"-- Could not script {node.QualifiedName}: {ex.Message}\r\n";
        }

        ScriptRequested?.Invoke(this, new ScriptRequest(connectionId, node.Database, script));
    }

    [RelayCommand]
    private void NewQuery(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        if (item is not null)
        {
            ScriptRequested?.Invoke(this, new ScriptRequest(item.Context.Connection.Profile.Id, item.Node?.Database, ""));
        }
    }

    [RelayCommand]
    private void Refresh(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        if (item is not null)
        {
            item.Refresh();
            return;
        }

        foreach (var root in Roots)
        {
            root.Refresh();
        }
    }

    public void RefreshAll()
    {
        foreach (var root in Roots)
        {
            root.Refresh();
        }
    }

    [RelayCommand]
    private void CopyName(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        if (item?.Node is { } node)
        {
            _clipboard.SetText(node.Kind == ExplorerNodeKind.Column ? node.Name : node.QualifiedName);
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync(ExplorerItemViewModel? item)
    {
        item ??= Selected;
        if (item is not null)
        {
            await _connections.DisconnectAsync(item.Context.Connection.Profile.Id);
        }
    }

    /// <summary>The server (connection) the current selection belongs to.</summary>
    public Guid? SelectedConnectionId => Selected?.Context.Connection.Profile.Id;

    public string? SelectedDatabase => Selected?.Node?.Database;
}

public sealed record ExplorerContext(IServerConnection Connection, IDataProvider Provider);

public sealed partial class ExplorerItemViewModel : ObservableObject
{
    private CancellationTokenSource? _loadCts;
    private bool _loaded;

    private ExplorerItemViewModel(ExplorerContext context, ExplorerNode? node, string label, string? detail, bool hasChildren, bool isPlaceholder = false)
    {
        Context = context;
        Node = node;
        Label = label;
        Detail = detail;
        HasChildren = hasChildren;
        IsPlaceholder = isPlaceholder;
        if (hasChildren)
        {
            Children.Add(Placeholder(context));
        }
    }

    public static ExplorerItemViewModel CreateServer(ExplorerContext context) =>
        new(context, null, context.Connection.Profile.DisplayName, context.Connection.Server.ProductVersion, hasChildren: true);

    private static ExplorerItemViewModel FromNode(ExplorerContext context, ExplorerNode node) =>
        new(context, node, node.Kind is ExplorerNodeKind.Column or ExplorerNodeKind.Database or ExplorerNodeKind.Folder ? node.Name : node.QualifiedName, node.Detail, node.HasChildren);

    private static ExplorerItemViewModel Placeholder(ExplorerContext context, string text = "Loading…") =>
        new(context, null, text, null, hasChildren: false, isPlaceholder: true);

    public ExplorerContext Context { get; }

    /// <summary>Null for the server root and placeholders.</summary>
    public ExplorerNode? Node { get; }

    public string Label { get; }

    public string? Detail { get; }

    public bool HasChildren { get; }

    public bool IsPlaceholder { get; }

    public bool IsServer => Node is null && !IsPlaceholder;

    /// <summary>Icon glyph (Segoe Fluent Icons / MDL2) by node kind.</summary>
    public string Glyph => IsPlaceholder ? "" : Node?.Kind switch
    {
        null => "\uE968",                               // server (network tower)
        ExplorerNodeKind.Database => "\uE1D3",          // database
        ExplorerNodeKind.Folder => "\uE8B7",            // folder
        ExplorerNodeKind.Table => "\uE80A",             // grid
        ExplorerNodeKind.View => "\uE890",              // view (eye)
        ExplorerNodeKind.StoredProcedure => "\uE768",   // play
        ExplorerNodeKind.Function => "\uE943",          // code
        ExplorerNodeKind.Trigger => "\uE945",           // lightning bolt
        ExplorerNodeKind.Column => Node.Tag == "PK" ? "\uE735" : "\u2022", // star for PK, dot for column
        _ => "",
    };

    /// <summary>Palette key used by the view to colour the glyph.</summary>
    public string GlyphCategory => Node?.Kind switch
    {
        null => "Server",
        ExplorerNodeKind.Database => "Database",
        ExplorerNodeKind.Table or ExplorerNodeKind.View or ExplorerNodeKind.Column => "Table",
        ExplorerNodeKind.StoredProcedure or ExplorerNodeKind.Function or ExplorerNodeKind.Trigger => "Code",
        _ => "Folder",
    };

    public ObservableCollection<ExplorerItemViewModel> Children { get; } = [];

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !_loaded && HasChildren)
        {
            _ = LoadChildrenAsync();
        }
    }

    public void Refresh()
    {
        if (!HasChildren)
        {
            return;
        }

        CancelLoad();
        _loaded = false;
        Children.Clear();
        Children.Add(Placeholder(Context));
        if (IsExpanded)
        {
            _ = LoadChildrenAsync();
        }
    }

    internal void CancelLoad()
    {
        _loadCts?.Cancel();
        _loadCts = null;
    }

    private async Task LoadChildrenAsync()
    {
        _loaded = true;
        CancelLoad();
        var cts = _loadCts = new CancellationTokenSource();
        try
        {
            var nodes = await Context.Provider.Explorer.GetChildrenAsync(Context.Connection, Node, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Children.Clear();
            foreach (var node in nodes)
            {
                Children.Add(FromNode(Context, node));
            }

            if (nodes.Count == 0)
            {
                Children.Add(Placeholder(Context, "(empty)"));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _loaded = false; // let the user retry by collapsing/expanding or Refresh
            Children.Clear();
            Children.Add(Placeholder(Context, $"Error: {ex.Message}"));
        }
    }
}
