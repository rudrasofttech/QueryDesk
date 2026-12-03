using System.Globalization;

namespace QueryDesk.Core.Text;

/// <summary>
/// One place that decides how database values become text, so the grid, clipboard and
/// CSV export agree. Formatting is culture-invariant: a developer tool should show
/// 1234.5 and 2026-12-03, not locale-specific variants that change when pasted.
/// </summary>
public static class ValueFormatter
{
    private const int MaxDisplayBinaryBytes = 64;

    /// <summary>Full-fidelity text for CSV export. Null becomes an empty string.</summary>
    public static string ToInvariantString(object? value) => value switch
    {
        null or DBNull => "",
        string s => s,
        bool b => b ? "1" : "0",
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString(@"hh\:mm\:ss\.FFFFFFF", CultureInfo.InvariantCulture).TrimEnd('.'),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture).TrimEnd('.'),
        Guid g => g.ToString("D").ToUpperInvariant(),
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>Text for the clipboard: like export, but SQL NULL is written as NULL (as SSMS does).</summary>
    public static string ToClipboardString(object? value) => value is null or DBNull ? "NULL" : ToInvariantString(value);

    /// <summary>Single-line, length-limited text for a grid cell.</summary>
    public static string ToDisplayString(object? value, int maxLength)
    {
        switch (value)
        {
            case null or DBNull:
                return "NULL";
            case byte[] bytes when bytes.Length > MaxDisplayBinaryBytes:
                return "0x" + Convert.ToHexString(bytes, 0, MaxDisplayBinaryBytes) + "…";
        }

        var text = ToInvariantString(value);
        bool truncated = false;
        if (text.Length > maxLength)
        {
            text = text[..maxLength];
            truncated = true;
        }

        if (text.AsSpan().IndexOfAny('\r', '\n', '\t') >= 0)
        {
            text = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        }

        return truncated ? text + "…" : text;
    }
}
