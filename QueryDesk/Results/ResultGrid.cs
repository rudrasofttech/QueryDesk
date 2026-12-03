using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using QueryDesk.Core.Models;
using QueryDesk.Core.Text;
using QueryDesk.Services;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

/// <summary>Text column that remembers which value index of the row array it shows.</summary>
public sealed class ResultColumnBinding : DataGridTextColumn
{
    public int Index { get; init; }
}

/// <summary>
/// DataGrid specialised for result sets:
/// - columns are generated from the result schema (no reflection over row objects);
/// - row and column virtualization with container recycling and a fixed row height;
/// - sorting is done by <see cref="ResultSetViewModel.SortAsync"/> on a background thread,
///   not by the CollectionView (which compares via reflection and stalls on 100k rows);
/// - copy uses the raw values (full text, NULL), not the truncated display text.
/// </summary>
public sealed class ResultGrid : DataGrid
{
    public static readonly RoutedUICommand CopyWithHeadersCommand = new("Copy with Headers", nameof(CopyWithHeadersCommand), typeof(ResultGrid));
    public static readonly RoutedUICommand CopyRowsCommand = new("Copy Row(s)", nameof(CopyRowsCommand), typeof(ResultGrid));
    public static readonly RoutedUICommand CopyCellCommand = new("Copy Cell", nameof(CopyCellCommand), typeof(ResultGrid));

    private ResultSetViewModel? _resultSet;
    private bool _widthsMeasured;

    static ResultGrid()
    {
        // Reuse DataGrid's theme template.
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ResultGrid), new FrameworkPropertyMetadata(typeof(DataGrid)));
    }

    public ResultGrid()
    {
        AutoGenerateColumns = false;
        IsReadOnly = true;
        CanUserAddRows = false;
        CanUserDeleteRows = false;
        CanUserReorderColumns = true;
        CanUserResizeColumns = true;
        CanUserResizeRows = false;
        CanUserSortColumns = true;
        SelectionUnit = DataGridSelectionUnit.Cell;
        SelectionMode = DataGridSelectionMode.Extended;
        EnableRowVirtualization = true;
        EnableColumnVirtualization = true;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Item);
        ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader;

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) => { CopySelection(withHeaders: false); e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(CopyWithHeadersCommand, (_, _) => CopySelection(withHeaders: true)));
        CommandBindings.Add(new CommandBinding(CopyRowsCommand, (_, _) => CopyRows()));
        CommandBindings.Add(new CommandBinding(CopyCellCommand, (_, _) => CopyCurrentCell()));
        InputBindings.Add(new KeyBinding(CopyWithHeadersCommand, Key.C, ModifierKeys.Control | ModifierKeys.Shift));

        DataContextChanged += (_, _) => Rebind();
    }

    private void Rebind()
    {
        if (_resultSet is not null)
        {
            _resultSet.Rows.CollectionChanged -= OnRowsChanged;
        }

        ItemsSource = null;
        Columns.Clear();
        _widthsMeasured = false;
        _resultSet = DataContext as ResultSetViewModel;
        if (_resultSet is null)
        {
            ContextMenu = null;
            return;
        }

        var converter = new CellDisplayConverter(_resultSet.MaxCellLength);
        for (int i = 0; i < _resultSet.Columns.Count; i++)
        {
            Columns.Add(CreateColumn(_resultSet.Columns[i], i, converter));
        }

        ContextMenu = BuildContextMenu(_resultSet);
        _resultSet.Rows.CollectionChanged += OnRowsChanged;
        ItemsSource = _resultSet.Rows;
        MeasureColumnWidths();
    }

    private static ResultColumnBinding CreateColumn(ResultColumn column, int index, IValueConverter converter)
    {
        var path = $"[{index}]";

        // NULL is shown dimmed and italic so it can't be confused with the string 'NULL'.
        var nullTrigger = new DataTrigger { Binding = new Binding(path), Value = null };
        nullTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("QD.Brush.Null")));
        nullTrigger.Setters.Add(new Setter(TextBlock.FontStyleProperty, FontStyles.Italic));

        var elementStyle = new Style(typeof(TextBlock));
        elementStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 0, 6, 0)));
        elementStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        elementStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        if (IsNumeric(column.ClrType))
        {
            elementStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        }

        elementStyle.Triggers.Add(nullTrigger);

        return new ResultColumnBinding
        {
            Index = index,
            Header = new TextBlock { Text = column.Name, ToolTip = column.DataTypeName },
            Binding = new Binding(path) { Mode = BindingMode.OneWay, Converter = converter },
            ElementStyle = elementStyle,
            SortMemberPath = path,
            Width = new DataGridLength(EstimateWidth(column.Name, column.ClrType, null)),
        };
    }

    private void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (!_widthsMeasured)
        {
            MeasureColumnWidths();
        }
    }

    /// <summary>
    /// Sizes columns once, from the header and the first rows. Auto-width over a virtualized
    /// grid makes columns jump while scrolling, and measuring all rows defeats virtualization.
    /// </summary>
    private void MeasureColumnWidths()
    {
        if (_resultSet is null || _resultSet.Rows.Count == 0)
        {
            return;
        }

        _widthsMeasured = true;
        int sample = Math.Min(_resultSet.Rows.Count, 100);
        foreach (var column in Columns.OfType<ResultColumnBinding>())
        {
            int maxChars = 0;
            for (int r = 0; r < sample; r++)
            {
                var text = ValueFormatter.ToDisplayString(_resultSet.Rows[r][column.Index], 60);
                maxChars = Math.Max(maxChars, text.Length);
            }

            var info = _resultSet.Columns[column.Index];
            column.Width = new DataGridLength(EstimateWidth(info.Name, info.ClrType, maxChars));
        }
    }

    private static double EstimateWidth(string header, Type type, int? maxValueChars)
    {
        const double charWidth = 7.2;
        int chars = Math.Max(header.Length + 3, maxValueChars ?? DefaultChars(type));
        return Math.Clamp(chars * charWidth + 16, 50, 420);
    }

    private static int DefaultChars(Type type) =>
        type == typeof(DateTime) || type == typeof(DateTimeOffset) ? 23
        : type == typeof(Guid) ? 36
        : IsNumeric(type) ? 10
        : 16;

    private static bool IsNumeric(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
        type == typeof(decimal) || type == typeof(double) || type == typeof(float);

    protected override void OnSorting(DataGridSortingEventArgs e)
    {
        e.Handled = true; // never let the CollectionView sort
        if (_resultSet is not { CanSort: true } resultSet || e.Column is not ResultColumnBinding column)
        {
            return;
        }

        var direction = column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var c in Columns)
        {
            c.SortDirection = null;
        }

        column.SortDirection = direction;
        _ = resultSet.SortAsync(column.Index, direction == ListSortDirection.Ascending);
    }

    // ---------- Clipboard ----------

    private ContextMenu BuildContextMenu(ResultSetViewModel resultSet)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Copy", Command = ApplicationCommands.Copy, CommandTarget = this, InputGestureText = "Ctrl+C" });
        menu.Items.Add(new MenuItem { Header = "Copy with Headers", Command = CopyWithHeadersCommand, CommandTarget = this, InputGestureText = "Ctrl+Shift+C" });
        menu.Items.Add(new MenuItem { Header = "Copy Row(s)", Command = CopyRowsCommand, CommandTarget = this });
        menu.Items.Add(new MenuItem { Header = "Copy Cell", Command = CopyCellCommand, CommandTarget = this });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Select All", Command = ApplicationCommands.SelectAll, CommandTarget = this, InputGestureText = "Ctrl+A" });
        menu.Items.Add(new MenuItem { Header = "Export to CSV…", Command = resultSet.Owner.ExportCommand, CommandParameter = resultSet, InputGestureText = "Ctrl+Shift+E" });
        return menu;
    }

    private void CopySelection(bool withHeaders)
    {
        if (_resultSet is null || SelectedCells.Count == 0)
        {
            return;
        }

        var (rows, columns) = SelectionShape();
        CopyRowsAndColumns(rows, columns, withHeaders);
    }

    private void CopyRows()
    {
        if (_resultSet is null || SelectedCells.Count == 0)
        {
            return;
        }

        var (rows, _) = SelectionShape();
        var allColumns = Columns.OfType<ResultColumnBinding>().OrderBy(c => c.DisplayIndex).ToList();
        CopyRowsAndColumns(rows, allColumns, withHeaders: false);
    }

    private void CopyCurrentCell()
    {
        if (CurrentCell.Item is object?[] row && CurrentCell.Column is ResultColumnBinding column)
        {
            ClipboardService.TrySetText(ValueFormatter.ToClipboardString(row[column.Index]));
        }
    }

    /// <summary>Selected rows in display order and selected columns in display order (copied as a rectangle).</summary>
    private (List<object?[]> Rows, List<ResultColumnBinding> Columns) SelectionShape()
    {
        var rows = _resultSet!.Rows;
        var columns = new HashSet<ResultColumnBinding>();
        var rowSet = new HashSet<object?[]>(ReferenceEqualityComparer.Instance);
        foreach (var cell in SelectedCells)
        {
            if (cell.Item is object?[] row && cell.Column is ResultColumnBinding column)
            {
                rowSet.Add(row);
                columns.Add(column);
            }
        }

        // Ctrl+A on a huge grid: avoid a per-row lookup, just take everything in order.
        var orderedRows = rowSet.Count == rows.Count ? rows.ToList() : rows.Where(rowSet.Contains).ToList();
        return (orderedRows, columns.OrderBy(c => c.DisplayIndex).ToList());
    }

    private void CopyRowsAndColumns(List<object?[]> rows, List<ResultColumnBinding> columns, bool withHeaders)
    {
        var sb = new StringBuilder();
        if (withHeaders)
        {
            sb.AppendJoin('\t', columns.Select(c => _resultSet!.Columns[c.Index].Name)).Append("\r\n");
        }

        foreach (var row in rows)
        {
            for (int i = 0; i < columns.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\t');
                }

                sb.Append(ValueFormatter.ToClipboardString(row[columns[i].Index]));
            }

            sb.Append("\r\n");
        }

        ClipboardService.TrySetText(sb.ToString());
    }
}
