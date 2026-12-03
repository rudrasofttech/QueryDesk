namespace QueryDesk.Core.Text;

/// <summary>
/// VS Code-style fuzzy matching for the command palette and Quick Search.
/// The pattern's characters must appear in order (case-insensitive). Among all possible
/// alignments the best-scoring one is chosen (dynamic programming, O(pattern × candidate)),
/// rewarding word starts ("ol" → dbo.<b>O</b>rder<b>L</b>ines), contiguous runs and early
/// matches. A greedy first-occurrence scan gets these rankings wrong.
/// No heap allocations for names up to 256 characters.
/// </summary>
public static class FuzzyMatcher
{
    private const int NoMatch = int.MinValue / 2;
    private const int WordStartBonus = 8;
    private const int ContiguousBonus = 5;
    private const int ExactCaseBonus = 1;

    /// <returns>A score (higher is better), or -1 when <paramref name="candidate"/> does not match.</returns>
    public static int Score(ReadOnlySpan<char> pattern, ReadOnlySpan<char> candidate)
    {
        pattern = pattern.Trim();
        if (pattern.IsEmpty)
        {
            return 0;
        }

        int n = pattern.Length;
        int m = candidate.Length;
        if (n > m)
        {
            return -1;
        }

        Span<int> previous = m <= 256 ? stackalloc int[m] : new int[m];
        Span<int> current = m <= 256 ? stackalloc int[m] : new int[m];

        // Row 0: the first pattern character placed at j, penalised by how late it starts.
        for (int j = 0; j < m; j++)
        {
            previous[j] = Same(pattern[0], candidate[j])
                ? CharScore(pattern[0], candidate, j) - Math.Min(j, 10)
                : NoMatch;
        }

        for (int i = 1; i < n; i++)
        {
            int bestBeforeGap = NoMatch; // best previous[k] for k <= j - 2
            for (int j = 0; j < m; j++)
            {
                if (j >= 2)
                {
                    bestBeforeGap = Math.Max(bestBeforeGap, previous[j - 2]);
                }

                current[j] = NoMatch;
                if (j < i || !Same(pattern[i], candidate[j]))
                {
                    continue;
                }

                int adjacent = previous[j - 1] == NoMatch ? NoMatch : previous[j - 1] + ContiguousBonus;
                int best = Math.Max(adjacent, bestBeforeGap);
                if (best != NoMatch)
                {
                    current[j] = best + CharScore(pattern[i], candidate, j);
                }
            }

            var swap = previous;
            previous = current;
            current = swap;
        }

        int score = NoMatch;
        foreach (var s in previous)
        {
            score = Math.Max(score, s);
        }

        if (score == NoMatch)
        {
            return -1;
        }

        // Shorter names are closer to what was typed.
        score -= Math.Min((m - n) / 4, 10);

        if (m == n && candidate.Equals(pattern, StringComparison.OrdinalIgnoreCase))
        {
            score += 50;
        }
        else if (StartsAtWordBoundary(candidate, pattern))
        {
            score += 15;
        }

        return Math.Max(score, 1);
    }

    private static bool Same(char a, char b) => char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

    private static int CharScore(char patternChar, ReadOnlySpan<char> candidate, int index) =>
        1 + (IsWordStart(candidate, index) ? WordStartBonus : 0) + (candidate[index] == patternChar ? ExactCaseBonus : 0);

    /// <summary>The pattern appears verbatim (ignoring case) starting at a word start, e.g. "orders" in "dbo.Orders".</summary>
    private static bool StartsAtWordBoundary(ReadOnlySpan<char> candidate, ReadOnlySpan<char> pattern)
    {
        int offset = 0;
        while (offset <= candidate.Length - pattern.Length)
        {
            int found = candidate[offset..].IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return false;
            }

            if (IsWordStart(candidate, offset + found))
            {
                return true;
            }

            offset += found + 1;
        }

        return false;
    }

    private static bool IsWordStart(ReadOnlySpan<char> text, int index)
    {
        if (index == 0)
        {
            return true;
        }

        char previous = text[index - 1];
        char current = text[index];
        return previous is '.' or '_' or ' ' or '-' or '[' or ':' or '/'
            || (char.IsUpper(current) && char.IsLower(previous))
            || (char.IsDigit(current) && !char.IsDigit(previous));
    }
}
