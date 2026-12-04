using System;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Threading;
using TaskManager.Core.Services;
using TaskManager.Core.ViewModels;

namespace TaskManager;

// Shared by MainWindow.faml and MainWindow.xaml. Application logic is bound to MainViewModel; only window chrome
// (the GridNx title bar's caption buttons) and the startup probe live here.
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        StartupProbe.WindowInitializing();
        InitializeComponent();
        StartupProbe.WindowInitialized();
        // Messages use the themed MessageDialog (FAML / XAML) instead of MessageBox.
        DataContext = _viewModel = new MainViewModel(new DesktopService(request => MessageDialog.Show(this, request)), ThemeService.Instance);
        if (StartupProbe.ProbeOutputPath != null) ShowActivated = false;
        ContentRendered += OnContentRendered;
        StateChanged += (_, _) => UpdateWindowState();
        Closed += (_, _) => _viewModel.Stop();
        UpdateWindowState();
        ShowSortArrow();
    }

    // Column headers sort through the view model's typed comparer (no reflection-based SortDescriptions). The first
    // click on a number column sorts descending (largest first, as in Windows Task Manager), names ascending.
    private void OnProcessSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var processes = _viewModel.Processes;
        string member = e.Column.SortMemberPath;
        var direction = e.Column.SortDirection switch
        {
            ListSortDirection.Descending => ListSortDirection.Ascending,
            ListSortDirection.Ascending => ListSortDirection.Descending,
            _ => member is "Name" ? ListSortDirection.Ascending : ListSortDirection.Descending,
        };
        processes.SortBy(member, direction);
        ShowSortArrow();
    }

    private void ShowSortArrow()
    {
        foreach (var column in ProcessGrid.Columns)
            column.SortDirection = column.SortMemberPath == _viewModel.Processes.SortMember ? _viewModel.Processes.SortDirection : null;
    }

    private void OnContentRendered(object? sender, EventArgs e)
    {
        ContentRendered -= OnContentRendered;
        StartupProbe.FirstFrame();
        // ApplicationIdle runs after everything queued so far, including FAML's deferred subtrees (faml:Defer).
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            StartupProbe.Idle();
            if (StartupProbe.ProbeOutputPath != null) { Application.Current.Shutdown(); return; }
            _viewModel.Start();   // sampling starts once the UI is complete, in both builds
        }));
    }

    // A WindowChrome window extends past the screen edges when maximized; keep the content inside.
    private void UpdateWindowState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        Root.Margin = new Thickness(maximized ? 7 : 0);
        MaximizeButton.SetResourceReference(ContentProperty, maximized ? "Glyph.Restore" : "Glyph.Maximize");
        MaximizeButton.ToolTip = maximized ? "元に戻す" : "最大化";
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
