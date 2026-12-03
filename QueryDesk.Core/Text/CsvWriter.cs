namespace QueryDesk.Core.Text;

/// <summary>
/// Minimal RFC 4180 writer. Fields are quoted only when needed (delimiter, quote,
/// CR/LF, or leading/trailing whitespace). Rows end with CRLF, which Excel expects.
/// Writes into the caller's (buffered) TextWriter; no per-row allocations beyond the field text.
/// </summary>
public sealed class CsvWriter
{
    private readonly TextWriter _writer;
    private readonly char _delimiter;

    public CsvWriter(TextWriter writer, char delimiter = ',')
    {
        _writer = writer;
        _delimiter = delimiter;
    }

    public void WriteFields(IReadOnlyList<string> fields)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                _writer.Write(_delimiter);
            }

            WriteField(fields[i]);
        }

        _writer.Write("\r\n");
    }

    public void WriteValues(ReadOnlySpan<object?> values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0)
            {
                _writer.Write(_delimiter);
            }

            WriteField(ValueFormatter.ToInvariantString(values[i]));
        }

        _writer.Write("\r\n");
    }

    public void WriteField(string field)
    {
        if (!NeedsQuoting(field))
        {
            _writer.Write(field);
            return;
        }

        _writer.Write('"');
        foreach (var ch in field)
        {
            if (ch == '"')
            {
                _writer.Write('"');
            }

            _writer.Write(ch);
        }

        _writer.Write('"');
    }

    private bool NeedsQuoting(string field)
    {
        if (field.Length == 0)
        {
            return false;
        }

        if (char.IsWhiteSpace(field[0]) || char.IsWhiteSpace(field[^1]))
        {
            return true;
        }

        foreach (var ch in field)
        {
            if (ch == _delimiter || ch is '"' or '\r' or '\n')
            {
                return true;
            }
        }

        return false;
    }
}
