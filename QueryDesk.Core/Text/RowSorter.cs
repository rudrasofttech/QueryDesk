namespace QueryDesk.Core.Text;

/// <summary>
/// Sorts buffered result rows by one column. The results grid calls this on a background
/// thread instead of letting WPF's CollectionView sort (which uses reflection per comparison
/// and is far too slow for 100k+ rows). Stable, so repeated sorts behave predictably.
/// </summary>
public static class RowSorter
{
    public static List<object?[]> Sort(IReadOnlyList<object?[]> rows, int column, bool ascending)
    {
        var keyed = new (object? Key, int Index)[rows.Count];
        for (int i = 0; i < keyed.Length; i++)
        {
            keyed[i] = (rows[i][column], i);
        }

        // Array.Sort is not stable; the original index as a tiebreaker makes it so.
        int direction = ascending ? 1 : -1;
        Array.Sort(keyed, (a, b) =>
        {
            int c = SqlValueComparer.Instance.Compare(a.Key, b.Key) * direction;
            return c != 0 ? c : a.Index.CompareTo(b.Index);
        });

        var result = new List<object?[]>(keyed.Length);
        foreach (var (_, index) in keyed)
        {
            result.Add(rows[index]);
        }

        return result;
    }
}

/// <summary>Orders database values: NULL first, then natural order for same-typed values.</summary>
public sealed class SqlValueComparer : IComparer<object?>
{
    public static SqlValueComparer Instance { get; } = new();

    public int Compare(object? x, object? y)
    {
        if (x is DBNull) x = null;
        if (y is DBNull) y = null;

        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        if (x is string sx && y is string sy)
        {
            return StringComparer.OrdinalIgnoreCase.Compare(sx, sy);
        }

        if (x is byte[] bx && y is byte[] by)
        {
            return bx.AsSpan().SequenceCompareTo(by);
        }

        if (x.GetType() == y.GetType() && x is IComparable comparable)
        {
            return comparable.CompareTo(y);
        }

        if (IsNumeric(x) && IsNumeric(y))
        {
            return Convert.ToDecimal(x).CompareTo(Convert.ToDecimal(y));
        }

        return StringComparer.OrdinalIgnoreCase.Compare(
            ValueFormatter.ToInvariantString(x), ValueFormatter.ToInvariantString(y));
    }

    private static bool IsNumeric(object value) =>
        value is byte or short or int or long or decimal or sbyte or ushort or uint or ulong;
}
