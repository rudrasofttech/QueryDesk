using QueryDesk.Core.Text;

namespace QueryDesk.Tests;

public class FuzzyMatcherTests
{
    [Theory]
    [InlineData("ord", "dbo.Orders")]
    [InlineData("dbo.ol", "dbo.OrderLines")]
    [InlineData("ol", "dbo.OrderLines")]
    [InlineData("EXEC", "Query: Execute Query")]
    public void Matches_subsequences_case_insensitively(string pattern, string candidate)
    {
        Assert.True(FuzzyMatcher.Score(pattern, candidate) > 0);
    }

    [Theory]
    [InlineData("xyz", "dbo.Orders")]
    [InlineData("sredro", "dbo.Orders")] // order matters
    [InlineData("toolongpatternhere", "short")]
    public void Rejects_non_matches(string pattern, string candidate)
    {
        Assert.Equal(-1, FuzzyMatcher.Score(pattern, candidate));
    }

    [Fact]
    public void Exact_and_contiguous_matches_rank_above_scattered_ones()
    {
        int exact = FuzzyMatcher.Score("Orders", "Orders");
        int contiguous = FuzzyMatcher.Score("Orders", "dbo.Orders");
        int scattered = FuzzyMatcher.Score("Orders", "dbo.OldReportDetailsEntries");

        Assert.True(exact > contiguous);
        Assert.True(contiguous > scattered);
    }

    [Fact]
    public void Word_starts_beat_mid_word_matches()
    {
        int wordStarts = FuzzyMatcher.Score("ol", "dbo.OrderLines");
        int midWord = FuzzyMatcher.Score("ol", "dbo.Pools");

        Assert.True(wordStarts > midWord);
    }

    [Fact]
    public void Empty_pattern_matches_everything_neutrally()
    {
        Assert.Equal(0, FuzzyMatcher.Score("", "anything"));
    }
}

public class ValueFormatterTests
{
    [Fact]
    public void Null_is_empty_for_csv_and_NULL_for_display_and_clipboard()
    {
        Assert.Equal("", ValueFormatter.ToInvariantString(null));
        Assert.Equal("NULL", ValueFormatter.ToDisplayString(null, 100));
        Assert.Equal("NULL", ValueFormatter.ToClipboardString(DBNull.Value));
    }

    [Fact]
    public void Formats_are_culture_invariant_and_sql_friendly()
    {
        Assert.Equal("1234.5", ValueFormatter.ToInvariantString(1234.5m));
        Assert.Equal("1", ValueFormatter.ToInvariantString(true));
        Assert.Equal("2026-12-03 15:12:00", ValueFormatter.ToInvariantString(new DateTime(2026, 12, 3, 15, 12, 0)));
        Assert.Equal("2026-12-03 15:12:00.123", ValueFormatter.ToInvariantString(new DateTime(2026, 12, 3, 15, 12, 0, 123)));
        Assert.Equal("01:02:03", ValueFormatter.ToInvariantString(new TimeSpan(1, 2, 3)));
        Assert.Equal("0xDEAD", ValueFormatter.ToInvariantString(new byte[] { 0xDE, 0xAD }));
        Assert.Equal("6F9619FF-8B86-D011-B42D-00C04FC964FF", ValueFormatter.ToInvariantString(new Guid("6F9619FF-8B86-D011-B42D-00C04FC964FF")));
    }

    [Fact]
    public void Display_text_is_single_line_and_truncated()
    {
        Assert.Equal("a b c", ValueFormatter.ToDisplayString("a\r\nb\nc", 100));
        Assert.Equal("abc…", ValueFormatter.ToDisplayString("abcdef", 3));
    }

    [Fact]
    public void Large_binary_is_abbreviated_for_display_only()
    {
        var bytes = new byte[100];
        Assert.EndsWith("…", ValueFormatter.ToDisplayString(bytes, 10_000));
        Assert.Equal(2 + 200, ValueFormatter.ToInvariantString(bytes).Length);
    }
}

public class CsvWriterTests
{
    private static string Write(params object?[] values)
    {
        var sw = new StringWriter();
        new CsvWriter(sw).WriteValues(values);
        return sw.ToString();
    }

    [Fact]
    public void Plain_values_are_not_quoted() => Assert.Equal("1,abc,\r\n", Write(1, "abc", null));

    [Fact]
    public void Special_characters_are_quoted_and_quotes_doubled()
    {
        Assert.Equal("\"a,b\",\"say \"\"hi\"\"\",\"line1\nline2\"\r\n", Write("a,b", "say \"hi\"", "line1\nline2"));
    }

    [Fact]
    public void Leading_or_trailing_spaces_are_preserved_by_quoting() => Assert.Equal("\" x \"\r\n", Write(" x "));
}

public class TextSearchTests
{
    private const string Text = "SELECT name FROM Users; select Name from users;";

    [Fact]
    public void Case_insensitive_by_default_and_wraps()
    {
        var regex = TextSearch.TryCreate("select", new SearchOptions(), out _)!;

        var first = TextSearch.FindNext(Text, regex, 0);
        var second = TextSearch.FindNext(Text, regex, first!.Index + first.Length);
        var wrapped = TextSearch.FindNext(Text, regex, second!.Index + second.Length);

        Assert.Equal(0, first.Index);
        Assert.Equal(24, second.Index);
        Assert.Equal(0, wrapped!.Index);
    }

    [Fact]
    public void Match_case_and_whole_word()
    {
        var caseSensitive = TextSearch.TryCreate("Name", new SearchOptions(MatchCase: true), out _)!;
        Assert.Single(TextSearch.FindAll(Text, caseSensitive));

        var wholeWord = TextSearch.TryCreate("user", new SearchOptions(WholeWord: true), out _)!;
        Assert.Empty(TextSearch.FindAll(Text, wholeWord));
    }

    [Fact]
    public void Literal_mode_escapes_regex_characters()
    {
        var regex = TextSearch.TryCreate("a.b", new SearchOptions(), out _)!;
        Assert.Empty(TextSearch.FindAll("axb", regex));
        Assert.Single(TextSearch.FindAll("a.b", regex));
    }

    [Fact]
    public void Invalid_regex_reports_an_error()
    {
        Assert.Null(TextSearch.TryCreate("(unclosed", new SearchOptions(UseRegex: true), out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Find_previous_wraps_to_the_last_match()
    {
        var regex = TextSearch.TryCreate("users", new SearchOptions(), out _)!;
        var previous = TextSearch.FindPrevious(Text, regex, 0);
        Assert.Equal(41, previous!.Index);
    }

    [Fact]
    public void Regex_replacement_uses_groups_but_literal_replacement_does_not()
    {
        var regex = TextSearch.TryCreate(@"(\w+)@", new SearchOptions(UseRegex: true), out _)!;
        var match = TextSearch.FindAll("bob@", regex)[0];

        Assert.Equal("[bob]", TextSearch.GetReplacement(match, "[$1]", new SearchOptions(UseRegex: true)));
        Assert.Equal("[$1]", TextSearch.GetReplacement(match, "[$1]", new SearchOptions(UseRegex: false)));
    }

    [Fact]
    public void Is_match_at_checks_exact_selection()
    {
        var regex = TextSearch.TryCreate("name", new SearchOptions(), out _)!;
        Assert.True(TextSearch.IsMatchAt(Text, regex, 7, 4, out _));
        Assert.False(TextSearch.IsMatchAt(Text, regex, 6, 5, out _));
    }
}

public class RowSorterTests
{
    [Fact]
    public void Sorts_nulls_first_and_is_stable()
    {
        var rows = new List<object?[]>
        {
            new object?[] { 2, "b" },
            new object?[] { null, "n" },
            new object?[] { 1, "a1" },
            new object?[] { 1, "a2" },
        };

        var ascending = RowSorter.Sort(rows, 0, ascending: true);
        Assert.Equal(new object?[] { "n", "a1", "a2", "b" }, ascending.Select(r => r[1]));

        var descending = RowSorter.Sort(rows, 0, ascending: false);
        Assert.Equal(new object?[] { "b", "a1", "a2", "n" }, descending.Select(r => r[1]));
    }

    [Fact]
    public void Strings_sort_case_insensitively()
    {
        var rows = new List<object?[]> { new object?[] { "b" }, new object?[] { "A" }, new object?[] { "a" } };
        Assert.Equal(new object?[] { "A", "a", "b" }, RowSorter.Sort(rows, 0, true).Select(r => r[0]));
    }

    [Fact]
    public void Handles_100k_rows_quickly()
    {
        var random = new Random(42);
        var rows = Enumerable.Range(0, 100_000).Select(_ => new object?[] { random.Next(), $"r{random.Next()}" }).ToList();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sorted = RowSorter.Sort(rows, 0, ascending: true);
        watch.Stop();

        Assert.Equal(rows.Count, sorted.Count);
        for (int i = 1; i < sorted.Count; i++)
        {
            Assert.True((int)sorted[i - 1][0]! <= (int)sorted[i][0]!);
        }

        Assert.True(watch.ElapsedMilliseconds < 2_000, $"Sorting took {watch.ElapsedMilliseconds} ms");
    }
}
