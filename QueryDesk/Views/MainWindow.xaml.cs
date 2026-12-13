using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QueryDesk.Core.Storage;
using QueryDesk.Services;
using QueryDesk.ViewModels;

namespace QueryDesk.Views;

/// <summary>
/// Code-behind is limited to view concerns: window placement, pane sizes, and the
/// close sequence. All behaviour lives in <see cref="MainViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ThemeService _theme;
    private GridLength _resultsHeight = new(280);
    private bool _shutdownComplete;

    public MainWindow(MainViewModel viewModel, ThemeService theme)
    {
        _viewModel = viewModel;
        _theme = theme;
        DataContext = viewModel;
        InitializeComponent();

        RestoreLayout(viewModel.Layout);
        ApplyResultsVisibility();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        SourceInitialized += (_, _) => _theme.ApplyTitleBar(this);
        _theme.ThemeChanged += (_, _) => _theme.ApplyTitleBar(this);
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.StartBackgroundScratchCleanup();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ResultsVisible))
        {
            ApplyResultsVisibility();
        }
    }

    /// <summary>A hidden results pane gives its height back to the editor (Ctrl+R).</summary>
    private void ApplyResultsVisibility()
    {
        if (_viewModel.ResultsVisible)
        {
            ResultsRow.Height = _resultsHeight;
        }
        else
        {
            if (ResultsRow.ActualHeight > 0)
            {
                _resultsHeight = new GridLength(ResultsRow.ActualHeight);
            }

            ResultsRow.Height = new GridLength(0);
        }
    }

    private void RestoreLayout(WorkspaceState layout)
    {
        SidebarColumn.Width = new GridLength(Math.Clamp(layout.SidebarWidth, 160, 800));
        ConnectionsRow.Height = new GridLength(Math.Clamp(layout.ConnectionsHeight, 60, 600));
        _resultsHeight = new GridLength(Math.Clamp(layout.ResultsHeight, 60, 2000));

        if (layout.Window is { Width: > 200, Height: > 200 } placement && IsOnScreen(placement))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = placement.Left;
            Top = placement.Top;
            Width = placement.Width;
            Height = placement.Height;
            if (placement.Maximized)
            {
                WindowState = WindowState.Maximized;
            }
        }
    }

    private static bool IsOnScreen(WindowPlacement p) =>
        p.Left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
        p.Top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100 &&
        p.Left + p.Width > SystemParameters.VirtualScreenLeft + 100 &&
        p.Top > SystemParameters.VirtualScreenTop - 20;

    private void CaptureLayout()
    {
        var layout = _viewModel.Layout;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        layout.Window = new WindowPlacement
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = WindowState == WindowState.Maximized,
        };
        layout.SidebarWidth = SidebarColumn.ActualWidth;
        layout.ConnectionsHeight = ConnectionsRow.ActualHeight;
        layout.ResultsHeight = _viewModel.ResultsVisible && ResultsRow.ActualHeight > 0 ? ResultsRow.ActualHeight : _resultsHeight.Value;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_shutdownComplete)
        {
            return;
        }

        // Hot exit: defer the close, persist the workspace (including unsaved text), then close for real.
        e.Cancel = true;
        CaptureLayout();
        IsEnabled = false;
        try
        {
            await _viewModel.ShutdownAsync();
        }
        finally
        {
            _shutdownComplete = true;
            Close();
        }
    }

    private void OnDatabaseDropDownOpened(object? sender, EventArgs e)
    {
        if (_viewModel.ActiveDocument is { } document)
        {
            document.LoadDatabasesCommand.Execute(null);
        }
    }

    private void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is TabItem { DataContext: QueryDocumentViewModel document })
        {
            _viewModel.CloseDocumentCommand.Execute(document);
            e.Handled = true;
        }
    }
}
