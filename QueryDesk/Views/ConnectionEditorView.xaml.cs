using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

public partial class ConnectionEditorView : UserControl
{
    public ConnectionEditorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // A fresh editor starts with an empty password box ("unchanged" for saved connections).
        PasswordBox.Password = "";
        if (e.NewValue is ConnectionEditorViewModel vm)
        {
            vm.Password = null;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                ServerBox.Focus();
                ServerBox.SelectAll();
            });
        }
    }

    /// <summary>PasswordBox.Password is deliberately not a dependency property; push it to the view model by hand.</summary>
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is ConnectionEditorViewModel vm)
        {
            vm.Password = PasswordBox.Password;
        }
    }
}
