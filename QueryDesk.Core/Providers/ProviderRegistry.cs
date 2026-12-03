namespace QueryDesk.Core.Providers;

/// <summary>Resolves providers by id. Populated from DI (every registered <see cref="IDataProvider"/>).</summary>
public sealed class ProviderRegistry
{
    private readonly Dictionary<string, IDataProvider> _byId;

    public ProviderRegistry(IEnumerable<IDataProvider> providers)
    {
        All = providers.ToArray();
        if (All.Count == 0)
        {
            throw new InvalidOperationException("At least one data provider must be registered.");
        }

        _byId = All.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<IDataProvider> All { get; }

    public IDataProvider Default => All[0];

    public IDataProvider Get(string id) =>
        _byId.TryGetValue(id, out var provider)
            ? provider
            : throw new KeyNotFoundException($"No data provider is registered with id '{id}'.");

    public bool TryGet(string id, out IDataProvider provider) => _byId.TryGetValue(id, out provider!);
}
