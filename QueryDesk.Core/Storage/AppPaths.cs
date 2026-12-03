namespace QueryDesk.Core.Storage;

/// <summary>
/// File locations. User data (settings, connections, workspace) roams under %APPDATA%\QueryDesk;
/// machine-local caches (JIT startup profile) go under %LOCALAPPDATA%\QueryDesk.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory, string cacheDirectory)
    {
        DataDirectory = dataDirectory;
        CacheDirectory = cacheDirectory;
    }

    public string DataDirectory { get; }

    public string CacheDirectory { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string ConnectionsFile => Path.Combine(DataDirectory, "connections.json");

    public string WorkspaceFile => Path.Combine(DataDirectory, "workspace.json");

    public static AppPaths ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QueryDesk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QueryDesk"));
}
