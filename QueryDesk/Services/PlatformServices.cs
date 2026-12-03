using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using QueryDesk.Core.Security;
using QueryDesk.ViewModels;
using QueryDesk.Views;

namespace QueryDesk.Services;

/// <summary>DPAPI, CurrentUser scope: ciphertext is bound to this Windows account on this machine.</summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    // Application-specific entropy so other apps running as the same user can't trivially unprotect our blobs.
    private static readonly byte[] Entropy = "QueryDesk.Connections.v1"u8.ToArray();

    public string Protect(string plaintext)
    {
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public string Unprotect(string protectedValue)
    {
        var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

/// <summary>Marshals work to the UI thread. Abstracted so view models are testable without WPF.</summary>
public interface IUiDispatcher
{
    /// <param name="lowPriority">Run after pending input/render work (used to coalesce grid refreshes).</param>
    void Post(Action action, bool lowPriority = false);
}

public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;

    public void Post(Action action, bool lowPriority = false) =>
        _dispatcher.InvokeAsync(action, lowPriority ? DispatcherPriority.ContextIdle : DispatcherPriority.Background);
}

public interface IClipboardService
{
    void SetText(string text);
}

public sealed class ClipboardService : IClipboardService
{
    public void SetText(string text) => TrySetText(text);

    /// <summary>The clipboard is a shared resource; another app holding it open makes SetText throw. Retry briefly.</summary>
    public static bool TrySetText(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(20);
            }
        }

        return false;
    }
}

public enum SaveChangesChoice
{
    Save,
    Discard,
    Cancel,
}

public interface IDialogService
{
    IReadOnlyList<string> PickScriptsToOpen();

    string? PickSaveLocation(string title, string suggestedName, string filter);

    SaveChangesChoice AskSaveChanges(string documentName);

    bool Confirm(string message, string title);

    void ShowError(string message);

    /// <summary>
    /// Shows the connection form as a small modal window. <paramref name="createViewModel"/> receives
    /// the action that closes the window (called by Save and Cancel).
    /// </summary>
    void ShowConnectionEditor(Func<Action, ConnectionEditorViewModel> createViewModel);
}

/// <summary>Native Windows common dialogs and message boxes — no custom dialog windows.</summary>
public sealed class DialogService : IDialogService
{
    public const string SqlFilter = "SQL scripts (*.sql)|*.sql|All files (*.*)|*.*";
    public const string CsvFilter = "CSV (*.csv)|*.csv|All files (*.*)|*.*";

    public IReadOnlyList<string> PickScriptsToOpen()
    {
        var dialog = new OpenFileDialog { Filter = SqlFilter, Multiselect = true, Title = "Open script" };
        return ShowDialog(dialog) ? dialog.FileNames : [];
    }

    public string? PickSaveLocation(string title, string suggestedName, string filter)
    {
        var dialog = new SaveFileDialog { Filter = filter, FileName = suggestedName, Title = title, AddExtension = true };
        return ShowDialog(dialog) ? dialog.FileName : null;
    }

    public SaveChangesChoice AskSaveChanges(string documentName) =>
        Show($"Save changes to {documentName}?", "QueryDesk", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => SaveChangesChoice.Save,
            MessageBoxResult.No => SaveChangesChoice.Discard,
            _ => SaveChangesChoice.Cancel,
        };

    public bool Confirm(string message, string title) =>
        Show(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public void ShowError(string message) =>
        Show(message, "QueryDesk", MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowConnectionEditor(Func<Action, ConnectionEditorViewModel> createViewModel)
    {
        var window = new Window
        {
            Width = 400,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 640,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = Owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = Owner is { IsVisible: true } owner ? owner : null,
        };
        window.SetResourceReference(Window.BackgroundProperty, "QD.Brush.Sidebar");
        window.SetResourceReference(Window.ForegroundProperty, "QD.Brush.Foreground");
        window.SetResourceReference(Window.FontFamilyProperty, "QD.Font.Ui");
        window.FontSize = 12.5;

        var viewModel = createViewModel(window.Close);
        window.Title = viewModel.Title;
        window.Content = new ConnectionEditorView { DataContext = viewModel, Margin = new Thickness(6, 10, 6, 4) };
        window.ShowDialog();
    }

    private static Window? Owner => Application.Current?.MainWindow;

    private static bool ShowDialog(CommonDialog dialog) =>
        (Owner is { IsVisible: true } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    private static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { IsVisible: true } owner
            ? MessageBox.Show(owner, text, caption, buttons, image)
            : MessageBox.Show(text, caption, buttons, image);
}
