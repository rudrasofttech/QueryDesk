using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QueryDesk.Services;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

public partial class ResultsView : UserControl
{
    public ResultsView() => InitializeComponent();

    private void OnMessagesDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: MessageItem item, DataContext: MessagesPageViewModel page })
        {
            page.NavigateCommand.Execute(item);
        }
    }

    private void OnCopyMessages(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is ListBox list)
        {
            var text = string.Join(Environment.NewLine, list.SelectedItems.OfType<MessageItem>().Select(m => m.Text));
            if (text.Length > 0)
            {
                ClipboardService.TrySetText(text);
            }
        }
    }

    private void OnCopyAllMessages(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MessagesPageViewModel page)
        {
            ClipboardService.TrySetText(page.AllText());
        }
    }
}
