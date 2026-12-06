using System.Text;
using System.Text.RegularExpressions;
using QueryDesk.Core.Models;

namespace QueryDesk.Providers.SqlServer;

/// <summary>
/// Turns a module definition from sys.sql_modules into an editable script. SQL Server stores
/// the text exactly as the author wrote it — usually "CREATE PROCEDURE …", sometimes preceded
/// by comments, sometimes "CREATE OR ALTER". Only the leading CREATE keyword is rewritten; the
/// body (comments, formatting, casing) is left untouched. Pure string logic, unit-tested.
/// </summary>
public static partial class SqlModuleScripter
{
    // Matched at the first token after leading whitespace/comments.
    [GeneratedRegex(@"\GCREATE(?<orAlter>\s+OR\s+ALTER)?(?=\s+(?:PROC|PROCEDURE|VIEW|FUNCTION|TRIGGER)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateKeyword();

    /// <param name="usesAnsiNulls">sys.sql_modules.uses_ansi_nulls — the setting the module was created with.</param>
    /// <param name="usesQuotedIdentifier">sys.sql_modules.uses_quoted_identifier.</param>
    public static string Script(string definition, ScriptAction action, bool usesAnsiNulls, bool usesQuotedIdentifier)
    {
        var body = action switch
        {
            ScriptAction.Alter => RewriteCreate(definition, "ALTER"),
            ScriptAction.CreateOrAlter => RewriteCreate(definition, "CREATE OR ALTER"),
            _ => RewriteCreate(definition, "CREATE"),
        };

        // These two settings are captured when a module is created and change its behaviour,
        // so the script must re-apply the module's original values (as SSMS does).
        var sb = new StringBuilder();
        sb.Append("SET ANSI_NULLS ").Append(usesAnsiNulls ? "ON" : "OFF").Append("\r\nGO\r\n");
        sb.Append("SET QUOTED_IDENTIFIER ").Append(usesQuotedIdentifier ? "ON" : "OFF").Append("\r\nGO\r\n");
        sb.Append(body.TrimEnd());
        sb.Append("\r\nGO\r\n");
        return sb.ToString();
    }

    public static string ScriptDrop(ExplorerNode node)
    {
        var keyword = node.Kind switch
        {
            ExplorerNodeKind.View => "VIEW",
            ExplorerNodeKind.StoredProcedure => "PROCEDURE",
            ExplorerNodeKind.Function => "FUNCTION",
            ExplorerNodeKind.Trigger => "TRIGGER",
            ExplorerNodeKind.Table => "TABLE",
            _ => throw new ArgumentException($"{node.Kind} can't be dropped by script.", nameof(node)),
        };

        return $"DROP {keyword} IF EXISTS {Quote(node.Schema ?? "dbo")}.{Quote(node.Name)};\r\nGO\r\n";
    }

    private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";

    /// <summary>Replaces the leading CREATE [OR ALTER] with <paramref name="replacement"/>; returns the text unchanged if not found.</summary>
    public static string RewriteCreate(string definition, string replacement)
    {
        int start = SkipTrivia(definition);
        var match = CreateKeyword().Match(definition, start);
        if (!match.Success)
        {
            return definition;
        }

        return string.Concat(definition.AsSpan(0, match.Index), replacement, definition.AsSpan(match.Index + match.Length));
    }

    /// <summary>Index of the first character that is not whitespace, a -- comment or a (nested) /* */ comment.</summary>
    internal static int SkipTrivia(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            else if (i + 1 < text.Length && text[i] == '-' && text[i + 1] == '-')
            {
                int newline = text.IndexOf('\n', i);
                i = newline < 0 ? text.Length : newline + 1;
            }
            else if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*')
            {
                int depth = 1;
                i += 2;
                while (i < text.Length && depth > 0)
                {
                    if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*') { depth++; i += 2; }
                    else if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '/') { depth--; i += 2; }
                    else { i++; }
                }
            }
            else
            {
                break;
            }
        }

        return i;
    }
}
