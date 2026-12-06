using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QueryDesk.Core.Models;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

public partial class ExplorerView : UserControl
{
    public ExplorerView() => InitializeComponent();

    private ExplorerViewModel? ViewModel => DataContext as ExplorerViewModel;

    /// <summary>TreeView.SelectedItem is read-only, so selection is pushed to the view model here.</summary>
    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (ViewModel is { } vm)
        {
            vm.Selected = e.NewValue as ExplorerItemViewModel;
        }
    }

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // MouseDoubleClick is raised on every ancestor TreeViewItem; only the selected (clicked) one acts.
        // Tables, views, procedures and functions open a script; server/database/folder rows keep the default expand/collapse.
        if (sender is TreeViewItem { IsSelected: true, DataContext: ExplorerItemViewModel { IsPlaceholder: false, Node: { } node } item } &&
            node.Kind is not (ExplorerNodeKind.Folder or ExplorerNodeKind.Database))
        {
            ViewModel?.OpenCommand.Execute(item);
            e.Handled = true;
        }
    }

    private static readonly object TemplateItemTag = new();

    /// <summary>
    /// Inserts the selected node's "New …" templates at the top of the context menu. The list
    /// depends on the node (e.g. three function kinds on the Functions folder), so the items are
    /// rebuilt each time the menu opens rather than declared in XAML.
    /// </summary>
    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (ViewModel is not { } vm || Tree.ContextMenu is not { } menu)
        {
            return;
        }

        for (int i = menu.Items.Count - 1; i >= 0; i--)
        {
            if (menu.Items[i] is FrameworkElement { Tag: var tag } && ReferenceEquals(tag, TemplateItemTag))
            {
                menu.Items.RemoveAt(i);
            }
        }

        var templates = vm.NewObjectTemplates;
        if (templates.Count == 0)
        {
            return;
        }

        int index = 0;
        foreach (var template in templates)
        {
            menu.Items.Insert(index++, new MenuItem
            {
                Header = template.Title,
                Command = vm.NewFromTemplateCommand,
                CommandParameter = template,
                Tag = TemplateItemTag,
            });
        }

        menu.Items.Insert(index, new Separator { Tag = TemplateItemTag });
    }

    /// <summary>Right-click selects the item under the cursor so the context menu acts on it.</summary>
    private void OnItemRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeViewItem item && ReferenceEquals(item.DataContext, (e.OriginalSource as FrameworkElement)?.DataContext))
        {
            item.IsSelected = true;
            item.Focus();
        }
    }
}
