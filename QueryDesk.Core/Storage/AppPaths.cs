namespace QueryDesk.Core.Storage;

/// <summary>
/// File locations. User data (settings, connections, workspace) roams under %APPDATA%\QueryDesk;
/// machine-local caches (JIT startup profile) go under %LOCALAPPDATA%\QueryDesk.
/// Scratch SQL files are local under %USERPROFILE%\QueryDesk\Scratch unless overridden.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory, string cacheDirectory, string? scratchDirectory = null)
    {
        DataDirectory = dataDirectory;
        CacheDirectory = cacheDirectory;
        ScratchDirectory = string.IsNullOrWhiteSpace(scratchDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "QueryDesk", "Scratch")
            : Path.GetFullPath(scratchDirectory);
    }

    public string DataDirectory { get; }

    public string CacheDirectory { get; }

    public string ScratchDirectory { get; }

    public string ContextDirectory => Path.Combine(ScratchDirectory, ".querydesk");

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string ConnectionsFile => Path.Combine(DataDirectory, "connections.json");

    public string WorkspaceFile => Path.Combine(DataDirectory, "workspace.json");

    public static AppPaths ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QueryDesk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QueryDesk"));
}
