using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

/// <summary>
/// Keyboard handling for the palette: focus stays in the text box while Up/Down/PageUp/PageDown
/// move the selection, Enter accepts and Esc closes — the VS Code interaction model.
/// </summary>
public partial class QuickPickOverlay : UserControl
{
    private IInputElement? _previousFocus;

    public QuickPickOverlay()
    {
        InitializeComponent();
        IsVisibleChanged += OnIsVisibleChanged;
    }

    private QuickPickViewModel? ViewModel => DataContext as QuickPickViewModel;

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            _previousFocus = Keyboard.FocusedElement;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                QueryBox.Focus();
                Keyboard.Focus(QueryBox);
            });
        }
        else if (_previousFocus is UIElement { IsVisible: true } previous)
        {
            // Return focus to where the user was (usually the editor), unless the picked action moved it.
            var focused = Keyboard.FocusedElement;
            if (focused is null or Window || (focused is DependencyObject d && IsAncestorOf(d)))
            {
                previous.Focus();
            }

            _previousFocus = null;
        }
    }

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                vm.MoveSelection(1);
                break;
            case Key.Up:
                vm.MoveSelection(-1);
                break;
            case Key.PageDown:
                vm.MoveSelection(10);
                break;
            case Key.PageUp:
                vm.MoveSelection(-10);
                break;
            case Key.Enter:
                vm.AcceptCommand.Execute(null);
                break;
            case Key.Escape:
                vm.CloseCommand.Execute(null);
                break;
            default:
                return;
        }

        if (vm.SelectedItem is { } selected)
        {
            List.ScrollIntoView(selected);
        }

        e.Handled = true;
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: QuickPickItem item } &&
            ViewModel is { } vm)
        {
            vm.SelectedItem = item;
            vm.AcceptCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnBackdropMouseDown(object sender, MouseButtonEventArgs e) => ViewModel?.CloseCommand.Execute(null);
}
