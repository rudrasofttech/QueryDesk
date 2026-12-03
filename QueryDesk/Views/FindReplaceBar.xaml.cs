using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using QueryDesk.Core.Text;
using TextSearch = QueryDesk.Core.Text.TextSearch;

namespace QueryDesk.Views;

/// <summary>
/// Thin UI over <see cref="TextSearch"/> (which holds all the matching logic and is unit-tested).
/// Replace All is applied as one document update, so a single Ctrl+Z undoes it.
/// </summary>
public partial class FindReplaceBar : UserControl
{
    private TextEditor? _editor;

    public FindReplaceBar() => InitializeComponent();

    public void Attach(TextEditor editor) => _editor = editor;

    public void Open(bool replace)
    {
        Visibility = Visibility.Visible;
        SetReplaceVisible(replace);

        // Seed with a single-line selection, like every editor does.
        if (_editor is { SelectionLength: > 0 and < 200 } editor && !editor.SelectedText.Contains('\n'))
        {
            FindBox.Text = editor.SelectedText;
        }

        Dispatcher.BeginInvoke(() =>
        {
            FindBox.Focus();
            FindBox.SelectAll();
        });
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        _editor?.TextArea.Focus();
    }

    public void FindNext(bool forward)
    {
        if (_editor is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(FindBox.Text))
        {
            Open(ReplaceRow.Height.Value > 0);
            return;
        }

        var regex = BuildRegex();
        if (regex is null)
        {
            return;
        }

        var text = _editor.Text;
        var match = forward
            ? TextSearch.FindNext(text, regex, _editor.SelectionStart + _editor.SelectionLength)
            : TextSearch.FindPrevious(text, regex, _editor.SelectionStart);

        if (match is null)
        {
            Status.Text = "No results";
            return;
        }

        Status.Text = "";
        Select(match.Index, match.Length);
    }

    private Regex? BuildRegex()
    {
        var regex = TextSearch.TryCreate(FindBox.Text, Options, out var error);
        Status.Text = error is null ? "" : "Invalid pattern";
        return regex;
    }

    private SearchOptions Options => new(MatchCase.IsChecked == true, WholeWord.IsChecked == true, UseRegex.IsChecked == true);

    private void Select(int offset, int length)
    {
        if (_editor is null)
        {
            return;
        }

        _editor.Select(offset, length);
        var location = _editor.Document.GetLocation(offset);
        _editor.ScrollTo(location.Line, location.Column);
    }

    private void ReplaceCurrent()
    {
        if (_editor is null || BuildRegex() is not { } regex)
        {
            return;
        }

        var text = _editor.Text;
        if (TextSearch.IsMatchAt(text, regex, _editor.SelectionStart, _editor.SelectionLength, out var match))
        {
            var replacement = TextSearch.GetReplacement(match!, ReplaceBox.Text, Options);
            _editor.Document.Replace(_editor.SelectionStart, _editor.SelectionLength, replacement);
            _editor.Select(_editor.SelectionStart + replacement.Length, 0);
        }

        FindNext(forward: true);
    }

    private void ReplaceAll()
    {
        if (_editor is null || BuildRegex() is not { } regex)
        {
            return;
        }

        var matches = TextSearch.FindAll(_editor.Text, regex);
        if (matches.Count == 0)
        {
            Status.Text = "No results";
            return;
        }

        var options = Options;
        var replacementText = ReplaceBox.Text;
        _editor.Document.BeginUpdate(); // one undo step
        try
        {
            for (int i = matches.Count - 1; i >= 0; i--) // back to front keeps earlier offsets valid
            {
                var m = matches[i];
                _editor.Document.Replace(m.Index, m.Length, TextSearch.GetReplacement(m, replacementText, options));
            }
        }
        finally
        {
            _editor.Document.EndUpdate();
        }

        Status.Text = $"Replaced {matches.Count:N0}";
    }

    private void SetReplaceVisible(bool visible)
    {
        ReplaceRow.Height = visible ? GridLength.Auto : new GridLength(0);
        ToggleGlyph.Text = visible ? "\uE70D" : "\uE76C"; // chevron down / right (icon font)
    }

    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                FindNext(forward: (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void OnReplaceKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                ReplaceAll();
                e.Handled = true;
                break;
            case Key.Enter:
                ReplaceCurrent();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void OnFindTextChanged(object sender, TextChangedEventArgs e) => Status.Text = "";

    private void OnToggleReplace(object sender, RoutedEventArgs e) => SetReplaceVisible(ReplaceRow.Height.Value == 0);

    private void OnFindNext(object sender, RoutedEventArgs e) => FindNext(forward: true);

    private void OnFindPrevious(object sender, RoutedEventArgs e) => FindNext(forward: false);

    private void OnReplace(object sender, RoutedEventArgs e) => ReplaceCurrent();

    private void OnReplaceAll(object sender, RoutedEventArgs e) => ReplaceAll();

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
