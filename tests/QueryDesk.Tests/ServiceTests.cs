using System.Text;
using QueryDesk.Core.Models;
using QueryDesk.Core.Providers;
using QueryDesk.Core.Security;
using QueryDesk.Core.Services;
using QueryDesk.Core.Storage;

namespace QueryDesk.Tests;

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qd-tests-" + Guid.NewGuid().ToString("N"));

    public TempDirectory() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}

public class JsonFileStoreTests
{
    [Fact]
    public async Task Missing_file_loads_defaults()
    {
        using var dir = new TempDirectory();
        var store = new JsonFileStore<AppSettings>(dir.File("settings.json"), QueryDeskJson.Settings);

        var result = await store.LoadAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(250_000, result.Value.MaxRowsPerResultSet);
    }

    [Fact]
    public async Task Round_trips_and_writes_camel_case_with_string_enums()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        var store = new JsonFileStore<AppSettings>(path, QueryDeskJson.Settings);

        await store.SaveAsync(new AppSettings { Theme = ThemeMode.Light, EditorFontSize = 15 });
        var json = await File.ReadAllTextAsync(path);
        var loaded = (await store.LoadAsync()).Value;

        Assert.True(json.Contains("\"theme\": \"Light\""), json);
        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.Equal(15d, loaded.EditorFontSize);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public async Task Hand_edited_json_with_comments_and_trailing_commas_is_accepted()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        await File.WriteAllTextAsync(path, "{\n  // my settings\n  \"theme\": \"System\",\n  \"editorFontSize\": 16,\n}");

        var result = await new JsonFileStore<AppSettings>(path, QueryDeskJson.Settings).LoadAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(ThemeMode.System, result.Value.Theme);
    }

    [Fact]
    public async Task Invalid_json_is_reported_backed_up_and_left_untouched()
    {
        using var dir = new TempDirectory();
        var path = dir.File("connections.json");
        await File.WriteAllTextAsync(path, "{ not json");

        var result = await new JsonFileStore<ConnectionsDocument>(path, QueryDeskJson.Connections).LoadAsync();

        Assert.False(result.IsSuccess);
        Assert.Equal("{ not json", await File.ReadAllTextAsync(path));
        Assert.True(File.Exists(path + ".invalid.bak"));
    }
}

public class SettingsServiceTests
{
    [Fact]
    public async Task Out_of_range_values_are_clamped()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        await File.WriteAllTextAsync(path, "{ \"editorFontSize\": 400, \"maxRowsPerResultSet\": -5, \"scratchRetentionDays\": 999999 }");
        var service = new SettingsService(new JsonFileStore<AppSettings>(path, QueryDeskJson.Settings));

        Assert.Null(await service.LoadAsync());
        Assert.Equal(48d, service.Current.EditorFontSize);
        Assert.Equal(0, service.Current.MaxRowsPerResultSet);
        Assert.Equal(3650, service.Current.ScratchRetentionDays);
    }

    [Fact]
    public async Task Invalid_file_keeps_previous_settings()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        var service = new SettingsService(new JsonFileStore<AppSettings>(path, QueryDeskJson.Settings));
        await File.WriteAllTextAsync(path, "{ \"theme\": \"Light\" }");
        await service.LoadAsync();

        await File.WriteAllTextAsync(path, "{ \"theme\": ");
        var error = await service.LoadAsync();

        Assert.NotNull(error);
        Assert.Equal(ThemeMode.Light, service.Current.Theme);
    }
}

public class ConnectionServiceTests
{
    [Fact]
    public async Task Passwords_are_stored_protected_never_plaintext()
    {
        using var dir = new TempDirectory();
        var (service, _, path) = Create(dir);
        var profile = new ConnectionProfile { Name = "dev", Server = "localhost", Authentication = AuthenticationKind.Password, UserName = "sa" };

        await service.SaveProfileAsync(profile, "s3cret!");

        var json = await File.ReadAllTextAsync(path);
        Assert.False(json.Contains("s3cret!"), "plaintext password leaked into connections.json");
        Assert.Equal("PROTECTED:s3cret!", FakeProtector.Reveal(service.Profiles[0].ProtectedPassword!));
    }

    [Fact]
    public async Task Provider_receives_the_unprotected_password_at_connect_time()
    {
        using var dir = new TempDirectory();
        var (service, provider, _) = Create(dir);
        var profile = new ConnectionProfile { Server = "db1", Authentication = AuthenticationKind.Password, UserName = "app" };
        await service.SaveProfileAsync(profile, "pw");

        await service.ConnectAsync(profile.Id);

        Assert.Equal("pw", provider.Manager.LastPassword);
        Assert.True(service.IsConnected(profile.Id));
    }

    [Fact]
    public async Task Concurrent_connects_share_one_attempt()
    {
        using var dir = new TempDirectory();
        var (service, provider, _) = Create(dir);
        var profile = new ConnectionProfile { Server = "db1" };
        await service.SaveProfileAsync(profile, null);
        provider.Manager.Gate = new TaskCompletionSource();

        var first = service.ConnectAsync(profile.Id);
        var second = service.ConnectAsync(profile.Id);
        provider.Manager.Gate.SetResult();

        Assert.True(ReferenceEquals(await first, await second));
        Assert.Equal(1, provider.Manager.ConnectCount);
    }

    [Fact]
    public async Task Editing_a_connected_profile_disconnects_it_and_notifies()
    {
        using var dir = new TempDirectory();
        var (service, _, _) = Create(dir);
        var profile = new ConnectionProfile { Server = "db1" };
        await service.SaveProfileAsync(profile, null);
        await service.ConnectAsync(profile.Id);
        var events = new List<bool>();
        service.ConnectionStateChanged += (_, e) => events.Add(e.IsConnected);

        var edited = service.Profiles[0].Clone();
        edited.Server = "db2";
        await service.SaveProfileAsync(edited, null);

        Assert.False(service.IsConnected(profile.Id));
        Assert.Equal(new[] { false }, events);
        Assert.Equal("db2", service.Find(profile.Id)!.Server);
    }

    [Fact]
    public async Task Switching_to_windows_auth_drops_the_saved_password()
    {
        using var dir = new TempDirectory();
        var (service, _, _) = Create(dir);
        var profile = new ConnectionProfile { Server = "db1", Authentication = AuthenticationKind.Password, UserName = "u" };
        await service.SaveProfileAsync(profile, "pw");

        var edited = service.Profiles[0].Clone();
        edited.Authentication = AuthenticationKind.Integrated;
        await service.SaveProfileAsync(edited, null);

        Assert.Null(service.Profiles[0].ProtectedPassword);
    }

    [Fact]
    public async Task Never_overwrites_an_unreadable_connections_file()
    {
        using var dir = new TempDirectory();
        var (service, _, path) = Create(dir);
        await File.WriteAllTextAsync(path, "{ broken");
        Assert.NotNull(await service.LoadAsync());

        await AssertThrows<InvalidOperationException>(() => service.SaveProfileAsync(new ConnectionProfile { Server = "x" }, null));
        Assert.Equal("{ broken", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Undecryptable_password_gives_a_helpful_test_result()
    {
        using var dir = new TempDirectory();
        var (service, _, _) = Create(dir);
        var profile = new ConnectionProfile { Server = "db1", Authentication = AuthenticationKind.Password, ProtectedPassword = "garbage-from-another-machine" };

        var result = await service.TestAsync(profile, newPassword: null);

        Assert.False(result.Success);
        Assert.True(result.Message.Contains("re-enter", StringComparison.OrdinalIgnoreCase) || result.Message.Contains("enter it again"), result.Message);
    }

    private static async Task AssertThrows<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }

        throw new Exception($"Expected {typeof(T).Name}");
    }

    private static (ConnectionService Service, FakeProvider Provider, string Path) Create(TempDirectory dir)
    {
        var path = dir.File("connections.json");
        var provider = new FakeProvider();
        var service = new ConnectionService(
            new JsonFileStore<ConnectionsDocument>(path, QueryDeskJson.Connections),
            new ProviderRegistry([provider]),
            new FakeProtector());
        return (service, provider, path);
    }

    private sealed class FakeProtector : ISecretProtector
    {
        public string Protect(string plaintext) => Convert.ToBase64String(Encoding.UTF8.GetBytes("PROTECTED:" + plaintext));

        public string Unprotect(string protectedValue)
        {
            var text = Reveal(protectedValue);
            return text.StartsWith("PROTECTED:", StringComparison.Ordinal)
                ? text["PROTECTED:".Length..]
                : throw new System.Security.Cryptography.CryptographicException("bad key");
        }

        public static string Reveal(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
            catch (FormatException) { throw new System.Security.Cryptography.CryptographicException("not base64"); }
        }
    }

    private sealed class FakeProvider : IDataProvider
    {
        public FakeConnectionManager Manager { get; } = new();

        public string Id => "sqlserver";

        public string DisplayName => "Fake";

        public string LanguageId => "tsql";

        public IReadOnlyList<AuthenticationKind> SupportedAuthentication => [AuthenticationKind.Integrated, AuthenticationKind.Password];

        public IConnectionManager Connections => Manager;

        public IQueryExecutor Executor => throw new NotSupportedException();

        public IObjectExplorerProvider Explorer => throw new NotSupportedException();
    }

    private sealed class FakeConnectionManager : IConnectionManager
    {
        public string? LastPassword { get; private set; }

        public int ConnectCount { get; private set; }

        public TaskCompletionSource? Gate { get; set; }

        public Task<ConnectionTestResult> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken) =>
            Task.FromResult(new ConnectionTestResult(true, "ok", TimeSpan.Zero));

        public async Task<IServerConnection> ConnectAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
        {
            ConnectCount++;
            LastPassword = password;
            if (Gate is not null)
            {
                await Gate.Task;
            }

            return new FakeConnection(profile);
        }
    }

    private sealed class FakeConnection(ConnectionProfile profile) : IServerConnection
    {
        public ConnectionProfile Profile { get; } = profile;

        public ServerInfo Server { get; } = new("16.0", "Developer", "fake");

        public Task<IQuerySession> OpenSessionAsync(string? database, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
