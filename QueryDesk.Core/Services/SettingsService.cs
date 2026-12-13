using QueryDesk.Core.Storage;

namespace QueryDesk.Core.Services;

/// <summary>Owns the current <see cref="AppSettings"/> and reloads them when settings.json is saved.</summary>
public sealed class SettingsService
{
    private readonly JsonFileStore<AppSettings> _store;

    public SettingsService(JsonFileStore<AppSettings> store) => _store = store;

    public AppSettings Current { get; private set; } = new();

    public string FilePath => _store.FilePath;

    public event EventHandler? Changed;

    /// <summary>
    /// Loads settings. On a parse error the previous settings stay active and the
    /// error is returned so the UI can show it (the user is probably mid-edit).
    /// </summary>
    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        // No ConfigureAwait(false): Changed must be raised on the caller's (UI) context.
        var result = await _store.LoadAsync(cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error;
        }

        Current = Normalize(result.Value);
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public Task SaveAsync(CancellationToken cancellationToken = default) => _store.SaveAsync(Current, cancellationToken);

    /// <summary>Writes the defaults if the file does not exist yet, so there is something to edit.</summary>
    public async Task EnsureFileExistsAsync(CancellationToken cancellationToken = default)
    {
        if (!_store.Exists)
        {
            await _store.SaveAsync(Current, cancellationToken);
        }
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.EditorFontSize = Math.Clamp(s.EditorFontSize, 6, 48);
        s.EditorTabSize = Math.Clamp(s.EditorTabSize, 1, 16);
        s.MaxRowsPerResultSet = Math.Max(0, s.MaxRowsPerResultSet);
        s.MaxCellDisplayLength = Math.Clamp(s.MaxCellDisplayLength, 16, 100_000);
        s.CommandTimeoutSeconds = Math.Max(0, s.CommandTimeoutSeconds);
        s.ScratchRetentionDays = Math.Clamp(s.ScratchRetentionDays, 0, 3650);
        if (string.IsNullOrWhiteSpace(s.EditorFontFamily))
        {
            s.EditorFontFamily = new AppSettings().EditorFontFamily;
        }

        return s;
    }
}
