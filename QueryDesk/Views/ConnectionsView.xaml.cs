using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

public partial class ConnectionsView : UserControl
{
    public ConnectionsView() => InitializeComponent();

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only react to double-clicks on an item, not on empty space or the scrollbar.
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: ConnectionItemViewModel item } &&
            DataContext is ConnectionsViewModel vm)
        {
            vm.ToggleCommand.Execute(item);
            e.Handled = true;
        }
    }
}
