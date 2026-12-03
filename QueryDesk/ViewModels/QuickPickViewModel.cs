using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QueryDesk.Core.Text;

namespace QueryDesk.ViewModels;

/// <param name="Label">Primary text; this is what the fuzzy filter matches.</param>
/// <param name="Description">Dimmed text after the label (e.g. "table · Sales").</param>
/// <param name="Hint">Right-aligned hint (e.g. a keyboard shortcut).</param>
/// <param name="Glyph">Short icon text.</param>
public sealed record QuickPickItem(string Label, string? Description, string? Hint, string? Glyph, Action Invoke);

/// <summary>
/// One overlay serves both the command palette (Ctrl+Shift+P) and Quick Search (Ctrl+P):
/// a list of items, a fuzzy filter, keyboard navigation. Less UI, less code, one muscle memory.
/// </summary>
public sealed partial class QuickPickViewModel : ObservableObject
{
    private const int MaxVisibleItems = 200;

    private IReadOnlyList<QuickPickItem> _all = [];
    private CancellationTokenSource? _loadCts;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _placeholder = "";

    [ObservableProperty]
    private string _query = "";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _statusText;

    [ObservableProperty]
    private IReadOnlyList<QuickPickItem> _items = [];

    [ObservableProperty]
    private QuickPickItem? _selectedItem;

    public void Show(string placeholder, IReadOnlyList<QuickPickItem> items)
    {
        CancelLoad();
        Placeholder = placeholder;
        _all = items;
        IsLoading = false;
        Query = "";
        Filter();
        IsOpen = true;
    }

    /// <summary>Opens immediately with a loading indicator; the list fills in when <paramref name="loader"/> completes.</summary>
    public async Task ShowAsync(string placeholder, Func<CancellationToken, Task<IReadOnlyList<QuickPickItem>>> loader)
    {
        CancelLoad();
        var cts = _loadCts = new CancellationTokenSource();

        Placeholder = placeholder;
        _all = [];
        Query = "";
        Items = [];
        IsLoading = true;
        StatusText = "Loading…";
        IsOpen = true;

        try
        {
            var items = await loader(cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _all = items;
            IsLoading = false;
            Filter();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            IsLoading = false;
            StatusText = ex.Message;
        }
    }

    partial void OnQueryChanged(string value) => Filter();

    [RelayCommand]
    private void Accept()
    {
        var item = SelectedItem;
        Close();
        item?.Invoke();
    }

    [RelayCommand]
    private void Close()
    {
        CancelLoad();
        IsOpen = false;
        _all = [];
        Items = [];
    }

    public void MoveSelection(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        int index = SelectedItem is null ? -1 : IndexOf(SelectedItem);
        index = Math.Clamp(index + delta, 0, Items.Count - 1);
        SelectedItem = Items[index];
    }

    private int IndexOf(QuickPickItem item)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (ReferenceEquals(Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    private void Filter()
    {
        if (IsLoading)
        {
            return;
        }

        IReadOnlyList<QuickPickItem> filtered;
        if (string.IsNullOrWhiteSpace(Query))
        {
            filtered = _all.Count <= MaxVisibleItems ? _all : _all.Take(MaxVisibleItems).ToList();
        }
        else
        {
            var scored = new List<(QuickPickItem Item, int Score)>();
            foreach (var item in _all)
            {
                int score = FuzzyMatcher.Score(Query, item.Label);
                if (score > 0)
                {
                    scored.Add((item, score));
                }
            }

            filtered = scored
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.Item.Label.Length)
                .Take(MaxVisibleItems)
                .Select(s => s.Item)
                .ToList();
        }

        Items = filtered;
        SelectedItem = filtered.Count > 0 ? filtered[0] : null;
        StatusText = filtered.Count == 0 ? (_all.Count == 0 ? "Nothing to show" : "No matches") : null;
    }

    private void CancelLoad()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }
}
