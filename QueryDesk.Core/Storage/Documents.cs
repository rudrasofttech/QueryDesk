using QueryDesk.Core.Models;

namespace QueryDesk.Core.Storage;

public enum ThemeMode
{
    Dark,
    Light,
    System,
}

/// <summary>settings.json — user preferences. Edited by hand via "Preferences: Open Settings (JSON)".</summary>
public sealed class AppSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.Light;

    public string EditorFontFamily { get; set; } = "Cascadia Mono, Consolas, Courier New";

    public double EditorFontSize { get; set; } = 13;

    public bool EditorWordWrap { get; set; }

    public bool EditorShowLineNumbers { get; set; } = true;

    public int EditorTabSize { get; set; } = 4;

    public bool EditorConvertTabsToSpaces { get; set; } = true;

    /// <summary>0 = no timeout.</summary>
    public int CommandTimeoutSeconds { get; set; }

    /// <summary>
    /// Rows kept in memory per result set. Rows beyond this are drained, not stored.
    /// 0 = unlimited (an explicit opt-in to load everything).
    /// Use "Execute to CSV" to stream unlimited rows straight to disk instead.
    /// </summary>
    public int MaxRowsPerResultSet { get; set; } = 250_000;

    /// <summary>Characters shown per grid cell; full values are still copied/exported.</summary>
    public int MaxCellDisplayLength { get; set; } = 500;

    public bool RestoreWorkspace { get; set; } = true;

    /// <summary>
    /// Optional scratch folder override. Null/empty uses the default:
    /// %USERPROFILE%\QueryDesk\Scratch.
    /// </summary>
    public string? ScratchFolder { get; set; }

    /// <summary>
    /// Retention in days for scratch .sql cleanup.
    /// 0 = never delete.
    /// </summary>
    public int ScratchRetentionDays { get; set; } = 30;

    /// <summary>
    /// Writes AI context files under &lt;scratch&gt;\.querydesk when enabled.
    /// Off by default.
    /// </summary>
    public bool AiContextFiles { get; set; }
}

/// <summary>connections.json</summary>
public sealed class ConnectionsDocument
{
    public int Version { get; set; } = 1;

    public List<ConnectionProfile> Connections { get; set; } = [];
}

/// <summary>workspace.json — open tabs and layout, restored on startup (VS Code-style hot exit).</summary>
public sealed class WorkspaceState
{
    public int Version { get; set; } = 2;

    public List<WorkspaceTab> Tabs { get; set; } = [];

    public int ActiveTabIndex { get; set; }

    public WindowPlacement? Window { get; set; }

    public double SidebarWidth { get; set; } = 270;

    public double ResultsHeight { get; set; } = 280;

    public double ConnectionsHeight { get; set; } = 170;

    public bool ResultsVisible { get; set; } = true;
}

public sealed class WorkspaceTab
{
    public string? FilePath { get; set; }

    public string? Title { get; set; }

    public bool IsTemporary { get; set; }

    /// <summary>
    /// Unsaved editor text for permanent tabs with pending edits.
    /// Temporary tabs persist through their backing file.
    /// </summary>
    public string? UnsavedText { get; set; }

    public Guid? ConnectionId { get; set; }

    public string? Database { get; set; }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }
}
