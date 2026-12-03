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
