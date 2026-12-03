using System.Text;
using System.Text.RegularExpressions;

namespace QueryDesk.Providers.SqlServer;

/// <param name="Text">Batch text exactly as written (leading blank lines kept so server line numbers map back).</param>
/// <param name="StartLine">1-based line in the script where <see cref="Text"/> begins.</param>
/// <param name="RepeatCount">From "GO n".</param>
public readonly record struct SqlBatch(string Text, int StartLine, int RepeatCount);

/// <summary>
/// Splits a script on GO separators the way SSMS/sqlcmd do: GO must be alone on its line
/// (optionally with a repeat count and a trailing -- comment) and is ignored inside
/// string literals, quoted/bracketed identifiers and (nested) block comments.
/// GO is a client-side convention, which is why it lives in the provider and not in Core.
/// </summary>
public static partial class TSqlBatchSplitter
{
    [GeneratedRegex(@"^\s*GO(?:\s+(?<count>\d+))?\s*(?:--.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GoLine();

    public static IReadOnlyList<SqlBatch> Split(string script)
    {
        var batches = new List<SqlBatch>();
        var current = new StringBuilder();
        var state = new ScanState();
        int lineNumber = 0;
        int batchStartLine = 1;
        int position = 0;

        while (position < script.Length)
        {
            int newline = script.IndexOf('\n', position);
            int end = newline < 0 ? script.Length : newline + 1;
            var line = script.AsSpan(position, end - position);
            position = end;
            lineNumber++;

            if (state.IsNormal && TryParseGo(line.TrimEnd("\r\n"), out int count))
            {
                AddBatch(batches, current, batchStartLine, count);
                current.Clear();
                batchStartLine = lineNumber + 1;
                continue;
            }

            current.Append(line);
            state.Scan(line);
        }

        AddBatch(batches, current, batchStartLine, 1);
        return batches;
    }

    private static void AddBatch(List<SqlBatch> batches, StringBuilder text, int startLine, int repeat)
    {
        // Mirror SSMS: drop the line break that preceded GO, skip batches that are only whitespace.
        var batchText = text.ToString().TrimEnd('\r', '\n');
        if (!string.IsNullOrWhiteSpace(batchText))
        {
            batches.Add(new SqlBatch(batchText, startLine, repeat));
        }
    }

    private static bool TryParseGo(ReadOnlySpan<char> line, out int count)
    {
        count = 1;
        if (line.Length < 2)
        {
            return false;
        }

        var match = GoLine().Match(line.ToString());
        if (!match.Success)
        {
            return false;
        }

        var group = match.Groups["count"];
        if (group.Success && int.TryParse(group.ValueSpan, out var n))
        {
            count = Math.Max(1, n);
        }

        return true;
    }

    /// <summary>Lexical state that can span lines.</summary>
    private struct ScanState
    {
        private char _quote;        // '\'' , '"', ']' while inside a literal/identifier, else '\0'
        private int _commentDepth;  // T-SQL block comments nest

        public readonly bool IsNormal => _quote == '\0' && _commentDepth == 0;

        public void Scan(ReadOnlySpan<char> line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                char next = i + 1 < line.Length ? line[i + 1] : '\0';

                if (_commentDepth > 0)
                {
                    if (c == '/' && next == '*') { _commentDepth++; i++; }
                    else if (c == '*' && next == '/') { _commentDepth--; i++; }
                    continue;
                }

                if (_quote != '\0')
                {
                    if (c == _quote)
                    {
                        if (next == _quote) { i++; }   // doubled = escaped
                        else { _quote = '\0'; }
                    }

                    continue;
                }

                switch (c)
                {
                    case '-' when next == '-':
                        return; // line comment: rest of the line is ignored
                    case '/' when next == '*':
                        _commentDepth = 1;
                        i++;
                        break;
                    case '\'':
                        _quote = '\'';
                        break;
                    case '"':
                        _quote = '"';
                        break;
                    case '[':
                        _quote = ']';
                        break;
                }
            }
        }
    }
}
