using System.Collections;
using System.Collections.Specialized;

namespace QueryDesk.Results;

/// <summary>
/// Grid item source for result rows. Deliberately NOT an ObservableCollection: raising one
/// Add notification per row is what makes naive WPF grids crawl at 100k rows. Rows are
/// appended in batches and the grid is told once via Reset; with row virtualization only
/// the ~40 visible rows are (re)generated. UI-thread only.
/// </summary>
public sealed class RowList : IList, IReadOnlyList<object?[]>, INotifyCollectionChanged
{
    private static readonly NotifyCollectionChangedEventArgs ResetArgs = new(NotifyCollectionChangedAction.Reset);

    private List<object?[]> _rows = [];

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _rows.Count;

    public object?[] this[int index] => _rows[index];

    public void AddRange(List<object?[]> rows) => _rows.AddRange(rows);

    public void ReplaceAll(List<object?[]> rows)
    {
        _rows = rows;
        NotifyReset();
    }

    public void Clear()
    {
        _rows = [];
        NotifyReset();
    }

    /// <summary>A copy of the row references (not the values) for background sorting/export.</summary>
    public List<object?[]> Snapshot() => new(_rows);

    public void NotifyReset() => CollectionChanged?.Invoke(this, ResetArgs);

    public IEnumerator<object?[]> GetEnumerator() => _rows.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _rows.GetEnumerator();

    object? IList.this[int index]
    {
        get => _rows[index];
        set => throw new NotSupportedException();
    }

    bool IList.IsReadOnly => true;

    bool IList.IsFixedSize => false;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    int IList.Add(object? value) => throw new NotSupportedException();

    void IList.Clear() => throw new NotSupportedException();

    bool IList.Contains(object? value) => value is object?[] row && _rows.Contains(row);

    int IList.IndexOf(object? value) => value is object?[] row ? _rows.IndexOf(row) : -1;

    void IList.Insert(int index, object? value) => throw new NotSupportedException();

    void IList.Remove(object? value) => throw new NotSupportedException();

    void IList.RemoveAt(int index) => throw new NotSupportedException();

    void ICollection.CopyTo(Array array, int index) => ((ICollection)_rows).CopyTo(array, index);
}
