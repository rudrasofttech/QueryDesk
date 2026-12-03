using CommunityToolkit.Mvvm.ComponentModel;
using QueryDesk.Core.Storage;

namespace QueryDesk.Services;

/// <summary>
/// Editor settings as a single bindable object shared by every tab, so changing
/// settings.json updates all open editors through bindings.
/// </summary>
public sealed partial class EditorPreferences : ObservableObject
{
    [ObservableProperty]
    private string _fontFamily = "Consolas";

    [ObservableProperty]
    private double _fontSize = 13;

    [ObservableProperty]
    private bool _wordWrap;

    [ObservableProperty]
    private bool _showLineNumbers = true;

    [ObservableProperty]
    private int _tabSize = 4;

    [ObservableProperty]
    private bool _convertTabsToSpaces = true;

    public void Apply(AppSettings settings)
    {
        FontFamily = settings.EditorFontFamily;
        FontSize = settings.EditorFontSize;
        WordWrap = settings.EditorWordWrap;
        ShowLineNumbers = settings.EditorShowLineNumbers;
        TabSize = settings.EditorTabSize;
        ConvertTabsToSpaces = settings.EditorConvertTabsToSpaces;
    }
}
