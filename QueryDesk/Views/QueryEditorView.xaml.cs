using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QueryDesk.Editor;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

/// <summary>
/// Hosts the single AvalonEdit instance. WPF's TabControl reuses one content presenter for
/// all tabs, so switching tabs swaps the bound TextDocument rather than creating editors —
/// N open tabs cost N text buffers, not N editor visual trees. Caret/scroll position is
/// saved to and restored from the outgoing/incoming view model.
/// </summary>
public partial class QueryEditorView : UserControl
{
    public static readonly RoutedUICommand FindCommand = new("Find", nameof(FindCommand), typeof(QueryEditorView));
    public static readonly RoutedUICommand ReplaceCommand = new("Replace", nameof(ReplaceCommand), typeof(QueryEditorView));
    public static readonly RoutedUICommand FindNextCommand = new("Find Next", nameof(FindNextCommand), typeof(QueryEditorView));
    public static readonly RoutedUICommand FindPreviousCommand = new("Find Previous", nameof(FindPreviousCommand), typeof(QueryEditorView));

    private QueryDocumentViewModel? _document;

    public QueryEditorView()
    {
        InitializeComponent();
        FindBar.Attach(Editor);

        CommandBindings.Add(new CommandBinding(FindCommand, (_, _) => FindBar.Open(replace: false)));
        CommandBindings.Add(new CommandBinding(ReplaceCommand, (_, _) => FindBar.Open(replace: true)));
        CommandBindings.Add(new CommandBinding(FindNextCommand, (_, _) => FindBar.FindNext(forward: true)));
        CommandBindings.Add(new CommandBinding(FindPreviousCommand, (_, _) => FindBar.FindNext(forward: false)));

        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.AllowScrollBelowDocument = true;
        Editor.TextArea.SelectionChanged += (_, _) => PushSelection();
        Editor.TextArea.Caret.PositionChanged += (_, _) => PushCaret();

        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            SqlHighlighting.ThemeChanged += OnThemeChanged;
            ApplyTheme();
        };
        Unloaded += (_, _) => SqlHighlighting.ThemeChanged -= OnThemeChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_document is not null)
        {
            _document.ViewState = (Editor.CaretOffset, Editor.VerticalOffset, Editor.HorizontalOffset);
            _document.NavigateToLineRequested -= OnNavigateToLine;
            _document.Editor.PropertyChanged -= OnEditorPreferencesChanged;
            _document.PropertyChanged -= OnDocumentPropertyChanged;
        }

        _document = e.NewValue as QueryDocumentViewModel;
        if (_document is null)
        {
            return;
        }

        _document.NavigateToLineRequested += OnNavigateToLine;
        _document.Editor.PropertyChanged += OnEditorPreferencesChanged;
        _document.PropertyChanged += OnDocumentPropertyChanged;
        ApplyIndentation();
        ApplyHighlighting();

        // The Document binding updates in the same pass; restore position after layout.
        var document = _document;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!ReferenceEquals(document, _document))
            {
                return;
            }

            var (caret, vertical, horizontal) = document.ViewState;
            Editor.CaretOffset = Math.Clamp(caret, 0, Editor.Document?.TextLength ?? 0);
            Editor.ScrollToVerticalOffset(vertical);
            Editor.ScrollToHorizontalOffset(horizontal);
            Editor.TextArea.Focus();
            PushCaret();
        });
    }

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QueryDocumentViewModel.LanguageId) or nameof(QueryDocumentViewModel.FilePath))
        {
            ApplyHighlighting();
        }
    }

    private void OnEditorPreferencesChanged(object? sender, PropertyChangedEventArgs e) => ApplyIndentation();

    private void ApplyIndentation()
    {
        if (_document is null)
        {
            return;
        }

        Editor.Options.IndentationSize = _document.Editor.TabSize;
        Editor.Options.ConvertTabsToSpaces = _document.Editor.ConvertTabsToSpaces;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTheme();

    private void ApplyTheme()
    {
        // These AvalonEdit visuals are not dependency properties we can bind in XAML.
        if (TryFindResource("QD.Brush.EditorForeground") is Brush caret)
        {
            Editor.TextArea.Caret.CaretBrush = caret;
        }

        if (TryFindResource("QD.Brush.EditorCurrentLine") is Brush currentLine)
        {
            Editor.TextArea.TextView.CurrentLineBackground = currentLine;
            Editor.TextArea.TextView.CurrentLineBorder = null;
        }

        ApplyHighlighting();
    }

    private void ApplyHighlighting() =>
        Editor.SyntaxHighlighting = SqlHighlighting.For(_document?.LanguageId, _document?.FilePath);

    private void PushSelection()
    {
        if (_document is null)
        {
            return;
        }

        var selection = Editor.TextArea.Selection;
        if (selection.IsEmpty || Editor.Document is null)
        {
            _document.SelectionStart = Editor.CaretOffset;
            _document.SelectionLength = 0;
            return;
        }

        var segment = selection.SurroundingSegment;
        _document.SelectionStart = segment.Offset;
        _document.SelectionLength = segment.Length;
    }

    private void PushCaret()
    {
        if (_document is null)
        {
            return;
        }

        var position = Editor.TextArea.Caret.Position;
        _document.CaretLine = position.Line;
        _document.CaretColumn = position.Column;
        if (Editor.TextArea.Selection.IsEmpty)
        {
            _document.SelectionStart = Editor.CaretOffset;
            _document.SelectionLength = 0;
        }
    }

    private void OnNavigateToLine(object? sender, int line)
    {
        if (Editor.Document is null || line < 1 || line > Editor.Document.LineCount)
        {
            return;
        }

        var documentLine = Editor.Document.GetLineByNumber(line);
        Editor.Select(documentLine.Offset, documentLine.Length);
        Editor.ScrollToLine(line);
        Editor.TextArea.Focus();
    }
}
