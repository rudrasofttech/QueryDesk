using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace QueryDesk.Editor;

/// <summary>
/// Maps a provider's language id ("tsql") to an AvalonEdit highlighting definition for the
/// current theme. Definitions are built lazily (first editor shown) and cached per theme.
/// Future providers add a language id and an .xshd here — the editor view doesn't change.
/// </summary>
public static class SqlHighlighting
{
    private static readonly Dictionary<string, string> DarkPalette = new()
    {
        ["Comment"] = "#6A9955",
        ["String"] = "#CE9178",
        ["Keyword"] = "#3CCFB8",
        ["Operator"] = "#8C8C8C",
        ["Function"] = "#DCDCAA",
        ["DataType"] = "#7FD8C8",
        ["Number"] = "#B5CEA8",
        ["Variable"] = "#9CDCFE",
        ["TempTable"] = "#C586C0",
    };

    private static readonly Dictionary<string, string> LightPalette = new()
    {
        ["Comment"] = "#008000",
        ["String"] = "#A31515",
        ["Keyword"] = "#005551",
        ["Operator"] = "#707070",
        ["Function"] = "#795E26",
        ["DataType"] = "#0EA08E",
        ["Number"] = "#098658",
        ["Variable"] = "#001080",
        ["TempTable"] = "#AF00DB",
    };

    private static IHighlightingDefinition? _tsqlDark;
    private static IHighlightingDefinition? _tsqlLight;
    private static string? _template;

    public static bool IsDark { get; private set; } = true;

    public static event EventHandler? ThemeChanged;

    public static void SetTheme(bool dark)
    {
        if (IsDark == dark && (_tsqlDark is not null || _tsqlLight is not null))
        {
            return;
        }

        IsDark = dark;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static IHighlightingDefinition? For(string? languageId, string? filePath = null)
    {
        if (filePath is not null && !filePath.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            // e.g. settings.json opened in a tab: use AvalonEdit's built-in definition if it has one.
            return HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(filePath));
        }

        return languageId switch
        {
            null or "tsql" => IsDark ? (_tsqlDark ??= Load(DarkPalette)) : (_tsqlLight ??= Load(LightPalette)),
            _ => null,
        };
    }

    private static IHighlightingDefinition Load(Dictionary<string, string> palette)
    {
        _template ??= ReadTemplate();
        var xshd = _template;
        foreach (var (name, color) in palette)
        {
            xshd = xshd.Replace($"\"${name}\"", $"\"{color}\"", StringComparison.Ordinal);
        }

        using var reader = XmlReader.Create(new StringReader(xshd));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private static string ReadTemplate()
    {
        using var stream = typeof(SqlHighlighting).Assembly.GetManifestResourceStream("QueryDesk.Editor.TSql.xshd")
            ?? throw new InvalidOperationException("TSql.xshd resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
