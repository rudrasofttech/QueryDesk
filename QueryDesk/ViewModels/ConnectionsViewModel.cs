using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QueryDesk.Core.Models;
using QueryDesk.Core.Services;
using QueryDesk.Services;

namespace QueryDesk.ViewModels;

public sealed partial class ConnectionItemViewModel : ObservableObject
{
    public ConnectionItemViewModel(ConnectionProfile profile, bool isConnected)
    {
        Profile = profile;
        _isConnected = isConnected;
    }

    public ConnectionProfile Profile { get; private set; }

    public Guid Id => Profile.Id;

    public string Name => Profile.DisplayName;

    public string Server => Profile.Server;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _error;

    internal void Update(ConnectionProfile profile)
    {
        Profile = profile;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Server));
    }
}

/// <summary>The Connections section of the sidebar. New/Edit open a small modal connection form.</summary>
public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly ConnectionService _connections;
    private readonly IDialogService _dialogs;

    public ConnectionsViewModel(ConnectionService connections, IDialogService dialogs)
    {
        _connections = connections;
        _dialogs = dialogs;
        _connections.ProfilesChanged += (_, _) => Reload();
        _connections.ConnectionStateChanged += OnConnectionStateChanged;
    }

    public ObservableCollection<ConnectionItemViewModel> Items { get; } = [];

    [ObservableProperty]
    private ConnectionItemViewModel? _selected;

    /// <summary>Raised when the user asks for a new query on a connection (handled by the shell).</summary>
    public event EventHandler<Guid>? NewQueryRequested;

    private void Reload()
    {
        var selectedId = Selected?.Id;
        var existing = Items.ToDictionary(i => i.Id);
        Items.Clear();
        foreach (var profile in _connections.Profiles.OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            if (existing.TryGetValue(profile.Id, out var item))
            {
                item.Update(profile);
                item.IsConnected = _connections.IsConnected(profile.Id);
            }
            else
            {
                item = new ConnectionItemViewModel(profile, _connections.IsConnected(profile.Id));
            }

            Items.Add(item);
        }

        Selected = Items.FirstOrDefault(i => i.Id == selectedId) ?? Items.FirstOrDefault();
    }

    private void OnConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        if (Items.FirstOrDefault(i => i.Id == e.ProfileId) is { } item)
        {
            item.IsConnected = e.IsConnected;
        }
    }

    [RelayCommand]
    private void New()
    {
        var provider = _connections.Providers.Default;
        _dialogs.ShowConnectionEditor(close => new ConnectionEditorViewModel(
            new ConnectionProfile { ProviderId = provider.Id, Server = "localhost" },
            isNew: true, provider.SupportedAuthentication, _connections, close));
    }

    [RelayCommand]
    private void Edit(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is null)
        {
            return;
        }

        var provider = _connections.GetProvider(item.Profile);
        _dialogs.ShowConnectionEditor(close =>
            new ConnectionEditorViewModel(item.Profile.Clone(), isNew: false, provider.SupportedAuthentication, _connections, close));
    }

    [RelayCommand]
    private async Task DeleteAsync(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is null || !_dialogs.Confirm($"Delete connection '{item.Name}'?", "Delete connection"))
        {
            return;
        }

        try
        {
            await _connections.DeleteProfileAsync(item.Id);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(ex.Message);
        }
    }

    /// <summary>Connect if disconnected, otherwise disconnect (double-click / Enter on an item).</summary>
    [RelayCommand]
    private async Task ToggleAsync(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is null)
        {
            return;
        }

        if (item.IsConnected)
        {
            await DisconnectAsync(item);
        }
        else
        {
            await ConnectAsync(item);
        }
    }

    [RelayCommand]
    public async Task ConnectAsync(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is null || item.IsBusy)
        {
            return;
        }

        item.IsBusy = true;
        item.Error = null;
        try
        {
            await _connections.ConnectAsync(item.Id);
        }
        catch (Exception ex)
        {
            item.Error = ex.Message;
            _dialogs.ShowError($"Could not connect to {item.Name}.\n\n{ex.Message}");
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DisconnectAsync(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is not null)
        {
            await _connections.DisconnectAsync(item.Id);
        }
    }

    [RelayCommand]
    private void NewQuery(ConnectionItemViewModel? item)
    {
        item ??= Selected;
        if (item is not null)
        {
            NewQueryRequested?.Invoke(this, item.Id);
        }
    }
}

public sealed partial class ConnectionEditorViewModel : ObservableObject
{
    private readonly ConnectionProfile _profile;
    private readonly ConnectionService _connections;
    private readonly Action _close;
    private CancellationTokenSource? _testCts;

    public ConnectionEditorViewModel(
        ConnectionProfile profile,
        bool isNew,
        IReadOnlyList<AuthenticationKind> supportedAuthentication,
        ConnectionService connections,
        Action close)
    {
        _profile = profile;
        _connections = connections;
        _close = close;
        IsNew = isNew;
        SupportedAuthentication = supportedAuthentication;

        _name = profile.Name;
        _server = profile.Server;
        _database = profile.Database ?? "";
        _useSqlAuthentication = profile.Authentication == AuthenticationKind.Password;
        _userName = profile.UserName ?? "";
        _encrypt = profile.Encrypt;
        _trustServerCertificate = profile.TrustServerCertificate;
        HasSavedPassword = profile.ProtectedPassword is not null;
    }

    public bool IsNew { get; }

    public string Title => IsNew ? "New connection" : "Edit connection";

    public IReadOnlyList<AuthenticationKind> SupportedAuthentication { get; }

    public bool HasSavedPassword { get; }

    public string PasswordHint => HasSavedPassword ? "(unchanged)" : "";

    /// <summary>Set from the PasswordBox in code-behind (PasswordBox.Password is intentionally not bindable). Null = unchanged.</summary>
    public string? Password { get; set; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(TestCommand))]
    private string _server;

    [ObservableProperty]
    private string _database;

    [ObservableProperty]
    private bool _useSqlAuthentication;

    [ObservableProperty]
    private string _userName;

    [ObservableProperty]
    private bool _encrypt;

    [ObservableProperty]
    private bool _trustServerCertificate;

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private string? _testResult;

    [ObservableProperty]
    private bool _testSucceeded;

    private bool HasServer() => !string.IsNullOrWhiteSpace(Server);

    [RelayCommand(CanExecute = nameof(HasServer))]
    private async Task TestAsync()
    {
        _testCts?.Cancel();
        _testCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        IsTesting = true;
        TestResult = "Connecting…";
        try
        {
            var result = await _connections.TestAsync(BuildProfile(), Password, _testCts.Token);
            TestSucceeded = result.Success;
            TestResult = result.Success ? $"{result.Message} ({result.Elapsed.TotalMilliseconds:N0} ms)" : result.Message;
        }
        catch (OperationCanceledException)
        {
            TestSucceeded = false;
            TestResult = "Timed out.";
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasServer))]
    private async Task SaveAsync()
    {
        try
        {
            await _connections.SaveProfileAsync(BuildProfile(), Password);
            _close();
        }
        catch (Exception ex)
        {
            TestSucceeded = false;
            TestResult = ex.Message;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _testCts?.Cancel();
        _close();
    }

    private ConnectionProfile BuildProfile()
    {
        var profile = _profile.Clone();
        profile.Name = Name.Trim();
        profile.Server = Server.Trim();
        profile.Database = string.IsNullOrWhiteSpace(Database) ? null : Database.Trim();
        profile.Authentication = UseSqlAuthentication ? AuthenticationKind.Password : AuthenticationKind.Integrated;
        profile.UserName = UseSqlAuthentication ? UserName.Trim() : null;
        profile.Encrypt = Encrypt;
        profile.TrustServerCertificate = TrustServerCertificate;
        return profile;
    }
}
