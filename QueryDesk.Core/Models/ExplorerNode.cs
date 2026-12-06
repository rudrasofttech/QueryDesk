namespace QueryDesk.Core.Models;

public enum ExplorerNodeKind
{
    Folder,
    Database,
    Table,
    View,
    StoredProcedure,
    Function,
    Trigger,
    Column,
}

/// <summary>What to script for an object. ALTER / CREATE OR ALTER apply to programmable objects; SELECT/INSERT/UPDATE/DELETE to tables.</summary>
public enum ScriptAction
{
    Alter,
    CreateOrAlter,
    Create,
    Drop,
    Select,
    Insert,
    Update,
    Delete,
}

/// <summary>A script offered at the top of the Object Explorer context menu ("New Stored Procedure…", "Delete Database…").</summary>
/// <param name="Title">Menu text.</param>
/// <param name="Script">The script opened in a new query tab. Never executed automatically.</param>
/// <param name="Database">Database the tab connects to; null = the clicked node's database. "master" for CREATE/DROP DATABASE.</param>
public sealed record ObjectTemplate(string Title, string Script, string? Database = null);

public enum ExplorerFolder
{
    None,
    SystemDatabases,
    Tables,
    Views,
    StoredProcedures,
    Functions,
    Triggers,
}

/// <summary>
/// Provider-neutral catalog node. Providers put engine-specific details in <see cref="Tag"/>
/// (e.g. the SQL Server object type code) — the UI never interprets it.
/// </summary>
public sealed record ExplorerNode(ExplorerNodeKind Kind, string Name)
{
    public string? Database { get; init; }

    public string? Schema { get; init; }

    /// <summary>Owning object name for columns.</summary>
    public string? Parent { get; init; }

    public ExplorerFolder Folder { get; init; }

    /// <summary>Secondary text shown dimmed next to the name (e.g. "int, not null").</summary>
    public string? Detail { get; init; }

    public bool HasChildren { get; init; }

    /// <summary>Opaque provider data.</summary>
    public string? Tag { get; init; }

    public string QualifiedName => Schema is null ? Name : $"{Schema}.{Name}";

    /// <summary>Objects whose source code can be scripted and altered.</summary>
    public bool IsProgrammable => Kind is ExplorerNodeKind.View or ExplorerNodeKind.StoredProcedure
        or ExplorerNodeKind.Function or ExplorerNodeKind.Trigger;

    /// <summary>Objects that support "Script as …": programmable objects and tables.</summary>
    public bool IsScriptable => IsProgrammable || Kind == ExplorerNodeKind.Table;

    /// <summary>Whether <paramref name="action"/> makes sense for this object.</summary>
    public bool Supports(ScriptAction action) => action switch
    {
        ScriptAction.Alter or ScriptAction.CreateOrAlter => IsProgrammable,
        ScriptAction.Create or ScriptAction.Drop => IsScriptable,
        _ => Kind == ExplorerNodeKind.Table,
    };
}
