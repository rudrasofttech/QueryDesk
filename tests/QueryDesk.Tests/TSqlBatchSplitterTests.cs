using QueryDesk.Providers.SqlServer;

namespace QueryDesk.Tests;

public class TSqlBatchSplitterTests
{
    [Fact]
    public void Script_without_go_is_one_batch()
    {
        var batches = TSqlBatchSplitter.Split("SELECT 1;\nSELECT 2;");

        var batch = Assert.Single(batches);
        Assert.Equal("SELECT 1;\nSELECT 2;", batch.Text);
        Assert.Equal(1, batch.StartLine);
        Assert.Equal(1, batch.RepeatCount);
    }

    [Fact]
    public void Splits_on_go_lines_and_tracks_start_lines()
    {
        var batches = TSqlBatchSplitter.Split("SELECT 1\r\nGO\r\nSELECT 2\r\ngo\r\n\r\nSELECT 3");

        Assert.Equal(3, batches.Count);
        Assert.Equal("SELECT 1", batches[0].Text);
        Assert.Equal(1, batches[0].StartLine);
        Assert.Equal("SELECT 2", batches[1].Text);
        Assert.Equal(3, batches[1].StartLine);
        Assert.Equal("\r\nSELECT 3", batches[2].Text);
        Assert.Equal(5, batches[2].StartLine); // leading blank line kept so server line numbers still map
    }

    [Fact]
    public void Go_with_count_and_trailing_comment()
    {
        var batches = TSqlBatchSplitter.Split("INSERT t DEFAULT VALUES\n  GO 5 -- seed\nSELECT 1");

        Assert.Equal(2, batches.Count);
        Assert.Equal(5, batches[0].RepeatCount);
        Assert.Equal(1, batches[1].RepeatCount);
    }

    [Theory]
    [InlineData("SELECT 'a\nGO\nb'")]                   // inside a string literal
    [InlineData("SELECT 1 /* comment\nGO\n*/")]         // inside a block comment
    [InlineData("SELECT 1 /* a /* nested */\nGO\n*/")]  // nested block comments
    [InlineData("SELECT [weird\nGO\nname] FROM t")]     // inside a bracketed identifier
    [InlineData("SELECT \"quoted\nGO\nname\" FROM t")]  // inside a quoted identifier
    public void Go_inside_literals_and_comments_is_not_a_separator(string script)
    {
        Assert.Single(TSqlBatchSplitter.Split(script));
    }

    [Fact]
    public void Escaped_quotes_do_not_end_the_string()
    {
        var batches = TSqlBatchSplitter.Split("SELECT 'it''s\nGO\nstill a string'\nGO\nSELECT 2");

        Assert.Equal(2, batches.Count);
        Assert.Equal("SELECT 2", batches[1].Text);
    }

    [Fact]
    public void Line_comment_hides_quote_characters()
    {
        var batches = TSqlBatchSplitter.Split("SELECT 1 -- don't\nGO\nSELECT 2");

        Assert.Equal(2, batches.Count);
    }

    [Theory]
    [InlineData("SELECT 1 GO")]      // not alone on its line
    [InlineData("GOTO label")]
    [InlineData("GO; SELECT 1")]
    public void Go_must_be_alone_on_its_line(string script)
    {
        Assert.Single(TSqlBatchSplitter.Split(script));
    }

    [Fact]
    public void Empty_batches_are_skipped()
    {
        var batches = TSqlBatchSplitter.Split("GO\n\nGO\nSELECT 1\nGO\n   \n");

        var batch = Assert.Single(batches);
        Assert.Equal("SELECT 1", batch.Text);
        Assert.Equal(4, batch.StartLine);
    }
}
