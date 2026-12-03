using System.Text.RegularExpressions;

namespace QueryDesk.Core.Text;

public sealed record SearchOptions(bool MatchCase = false, bool WholeWord = false, bool UseRegex = false);

/// <summary>
/// Find/replace engine used by the editor's find bar. Pure string logic so it is unit-tested
/// without a UI. Every search goes through a Regex (literal text is escaped) with a timeout,
/// so a pathological user regex cannot freeze the editor.
/// </summary>
public static class TextSearch
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    public static Regex? TryCreate(string pattern, SearchOptions options, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(pattern))
        {
            return null;
        }

        var expression = options.UseRegex ? pattern : Regex.Escape(pattern);
        if (options.WholeWord)
        {
            expression = $@"(?<!\w)(?:{expression})(?!\w)";
        }

        var regexOptions = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        if (!options.MatchCase)
        {
            regexOptions |= RegexOptions.IgnoreCase;
        }

        try
        {
            return new Regex(expression, regexOptions, MatchTimeout);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>First non-empty match at or after <paramref name="startOffset"/>, wrapping to the top if needed.</summary>
    public static Match? FindNext(string text, Regex regex, int startOffset, bool wrap = true)
    {
        startOffset = Math.Clamp(startOffset, 0, text.Length);
        var match = FirstNonEmpty(regex.Match(text, startOffset));
        if (match is null && wrap && startOffset > 0)
        {
            match = FirstNonEmpty(regex.Match(text, 0));
            if (match is not null && match.Index >= startOffset)
            {
                match = null;
            }
        }

        return match;
    }

    /// <summary>Last non-empty match that ends at or before <paramref name="startOffset"/>, wrapping to the bottom if needed.</summary>
    public static Match? FindPrevious(string text, Regex regex, int startOffset, bool wrap = true)
    {
        startOffset = Math.Clamp(startOffset, 0, text.Length);
        Match? before = null;
        Match? last = null;
        foreach (Match m in regex.Matches(text))
        {
            if (m.Length == 0)
            {
                continue;
            }

            if (m.Index + m.Length <= startOffset)
            {
                before = m;
            }

            last = m;
        }

        return before ?? (wrap ? last : null);
    }

    public static IReadOnlyList<Match> FindAll(string text, Regex regex)
    {
        var results = new List<Match>();
        foreach (Match m in regex.Matches(text))
        {
            if (m.Length > 0)
            {
                results.Add(m);
            }
        }

        return results;
    }

    /// <summary>Replacement text for one match: regex substitutions ($1, ${name}) only in regex mode.</summary>
    public static string GetReplacement(Match match, string replacement, SearchOptions options) =>
        options.UseRegex ? match.Result(replacement) : replacement;

    /// <summary>True if the text at [start, start+length) is exactly one match (used by "Replace" on the current selection).</summary>
    public static bool IsMatchAt(string text, Regex regex, int start, int length, out Match? match)
    {
        match = null;
        if (length == 0 || start < 0 || start + length > text.Length)
        {
            return false;
        }

        var candidate = regex.Match(text, start);
        if (candidate.Success && candidate.Index == start && candidate.Length == length)
        {
            match = candidate;
            return true;
        }

        return false;
    }

    private static Match? FirstNonEmpty(Match match)
    {
        while (match.Success && match.Length == 0)
        {
            match = match.NextMatch();
        }

        return match.Success ? match : null;
    }
}
