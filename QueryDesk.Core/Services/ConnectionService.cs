using System.Security.Cryptography;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Security;
using QueryDesk.Core.Storage;

namespace QueryDesk.Core.Services;

public sealed class ConnectionStateChangedEventArgs(Guid profileId, bool isConnected, IServerConnection? connection) : EventArgs
{
    public Guid ProfileId { get; } = profileId;

    public bool IsConnected { get; } = isConnected;

    public IServerConnection? Connection { get; } = connection;
}

/// <summary>
/// Saved profiles + the set of live server connections.
/// Owns password protection: providers receive a plaintext password only at connect
/// time and never see DPAPI. Designed to be used from the UI thread (no locking);
/// async work inside it awaits off-thread I/O and resumes on the caller's context.
/// </summary>
public sealed class ConnectionService : IAsyncDisposable
{
    private readonly JsonFileStore<ConnectionsDocument> _store;
    private readonly ProviderRegistry _providers;
    private readonly ISecretProtector _protector;
    private readonly List<ConnectionProfile> _profiles = [];
    private readonly Dictionary<Guid, IServerConnection> _open = [];
    private readonly Dictionary<Guid, Task<IServerConnection>> _connecting = [];
    private bool _loadFailed;

    public ConnectionService(JsonFileStore<ConnectionsDocument> store, ProviderRegistry providers, ISecretProtector protector)
    {
        _store = store;
        _providers = providers;
        _protector = protector;
    }

    public IReadOnlyList<ConnectionProfile> Profiles => _profiles;

    public ProviderRegistry Providers => _providers;

    public event EventHandler? ProfilesChanged;

    public event EventHandler<ConnectionStateChangedEventArgs>? ConnectionStateChanged;

    /// <returns>An error message if connections.json could not be read, otherwise null.</returns>
    public async Task<string?> LoadAsync(CancellationToken cancellationToken = default)
    {
        // No ConfigureAwait(false) anywhere in this class: events must fire on the caller's (UI) context.
        var result = await _store.LoadAsync(cancellationToken);
        _loadFailed = !result.IsSuccess;
        _profiles.Clear();
        _profiles.AddRange(result.Value.Connections);
        ProfilesChanged?.Invoke(this, EventArgs.Empty);
        return result.Error;
    }

    public ConnectionProfile? Find(Guid id) => _profiles.Find(p => p.Id == id);

    public IDataProvider GetProvider(ConnectionProfile profile) => _providers.Get(profile.ProviderId);

    public bool IsConnected(Guid id) => _open.ContainsKey(id);

    public IServerConnection? GetOpen(Guid id) => _open.GetValueOrDefault(id);

    public IReadOnlyCollection<IServerConnection> OpenConnections => _open.Values;

    /// <summary>Connects (or returns the existing connection). Concurrent calls for the same profile share one attempt.</summary>
    public Task<IServerConnection> ConnectAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        if (_open.TryGetValue(profileId, out var existing))
        {
            return Task.FromResult(existing);
        }

        if (_connecting.TryGetValue(profileId, out var pending))
        {
            return pending;
        }

        var profile = Find(profileId) ?? throw new InvalidOperationException("The connection no longer exists.");
        var task = ConnectCoreAsync(profile, cancellationToken);
        if (!task.IsCompleted)
        {
            // Only track in-flight attempts: a task that already finished (e.g. failed synchronously)
            // has run its cleanup and must not be cached.
            _connecting[profileId] = task;
        }

        return task;
    }

    private async Task<IServerConnection> ConnectCoreAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            var provider = GetProvider(profile);
            var connection = await provider.Connections
                .ConnectAsync(profile.Clone(), RevealPassword(profile), cancellationToken);

            _open[profile.Id] = connection;
            ConnectionStateChanged?.Invoke(this, new ConnectionStateChangedEventArgs(profile.Id, true, connection));
            return connection;
        }
        finally
        {
            _connecting.Remove(profile.Id);
        }
    }

    public async Task DisconnectAsync(Guid profileId)
    {
        if (!_open.Remove(profileId, out var connection))
        {
            return;
        }

        // Notify first so documents close their sessions before the pool is cleared.
        ConnectionStateChanged?.Invoke(this, new ConnectionStateChangedEventArgs(profileId, false, null));
        await connection.DisposeAsync();
    }

    /// <param name="newPassword">Password typed in the editor, or null to use the saved one.</param>
    public Task<ConnectionTestResult> TestAsync(ConnectionProfile profile, string? newPassword, CancellationToken cancellationToken = default)
    {
        string? password;
        try
        {
            password = newPassword ?? RevealPassword(profile);
        }
        catch (InvalidOperationException ex)
        {
            return Task.FromResult(new ConnectionTestResult(false, ex.Message, TimeSpan.Zero));
        }

        return GetProvider(profile).Connections.TestAsync(profile, password, cancellationToken);
    }

    /// <summary>Adds or updates a profile. A changed profile that is connected gets disconnected.</summary>
    /// <param name="newPassword">Plaintext to protect and store; null keeps the existing saved password.</param>
    public async Task SaveProfileAsync(ConnectionProfile profile, string? newPassword, CancellationToken cancellationToken = default)
    {
        var stored = profile.Clone();
        if (stored.Authentication == AuthenticationKind.Integrated)
        {
            stored.ProtectedPassword = null;
        }
        else if (newPassword is not null)
        {
            stored.ProtectedPassword = newPassword.Length == 0 ? null : _protector.Protect(newPassword);
        }

        var index = _profiles.FindIndex(p => p.Id == stored.Id);
        if (index >= 0)
        {
            _profiles[index] = stored;
            await DisconnectAsync(stored.Id);
        }
        else
        {
            _profiles.Add(stored);
        }

        await PersistAsync(cancellationToken);
        ProfilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteProfileAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        await DisconnectAsync(profileId);
        if (_profiles.RemoveAll(p => p.Id == profileId) > 0)
        {
            await PersistAsync(cancellationToken);
            ProfilesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private Task PersistAsync(CancellationToken cancellationToken)
    {
        if (_loadFailed)
        {
            // connections.json exists but could not be parsed; never overwrite it with a partial list.
            throw new InvalidOperationException(
                "connections.json could not be read, so changes were not saved to avoid overwriting it. Fix or remove the file and restart.");
        }

        var document = new ConnectionsDocument { Connections = [.. _profiles] };
        return _store.SaveAsync(document, cancellationToken);
    }

    private string? RevealPassword(ConnectionProfile profile)
    {
        if (profile.Authentication != AuthenticationKind.Password || profile.ProtectedPassword is null)
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(profile.ProtectedPassword);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new InvalidOperationException(
                $"The saved password for '{profile.DisplayName}' can't be decrypted by this Windows account. Edit the connection and enter it again.", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _open.Values)
        {
            await connection.DisposeAsync();
        }

        _open.Clear();
    }
}
