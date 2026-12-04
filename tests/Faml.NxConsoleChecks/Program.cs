using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using NxConsole;

namespace Faml.NxConsoleChecks;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--startup")
        {
            CheckStartup();
            return;
        }
        var app = new App();
        var window = new MainWindow();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(window.Title == "NxConsole", "main window initialization");
        Check(WindowChrome.GetWindowChrome(window) is { CaptionHeight: 0 }, "window chrome");
        Check(window.FindName("HistoryLog") == window.HistoryLog, "named custom control");
        Check(ReferenceEquals(window.HistoryLog.Lines, window.LogLines), "custom control binding");
        Check(window.TitleText.Text == window.Title, "title binding");
        Check(window.Resources["TitleThemeBrush"] is LinearGradientBrush { GradientStops.Count: 2 }, "gradient resource");
        Check(window.MinimizeButton.Style != null && window.MinimizeButton.Template != null, "resource style and template");
        Check(window.HistoryLog.ApplyTemplate(), "custom template application");
        Check(window.HistoryLog.Template.FindName("PART_ScrollViewer", window.HistoryLog) is ScrollViewer, "scroll viewer template part");
        Check(window.HistoryLog.Template.FindName("PART_Panel", window.HistoryLog) is VirtualizedTextBoxPanel, "panel template part");
        var dataTemplateRoot = window.SuggestionList.ItemTemplate.LoadContent() as StackPanel;
        Check(dataTemplateRoot is { Children.Count: 2 }, "data template tree");
        dataTemplateRoot!.DataContext = new { Name = "sample", Description = "details" };
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(((TextBlock)dataTemplateRoot.Children[0]).Text == "sample" && ((TextBlock)dataTemplateRoot.Children[1]).Text == "details", "data template bindings");
        Check(ReferenceEquals(window.SuggestionPopup.PlacementTarget, window.InputBox), "ElementName binding");
        var replacementBrush = new SolidColorBrush(Colors.Yellow);
        window.Resources["TitleThemeBrush"] = replacementBrush;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(ReferenceEquals(window.TitleText.Foreground, replacementBrush), "dynamic resource update");
        window.MinimizeButton.IsEnabled = false;
        Check(window.MinimizeButton.Foreground is SolidColorBrush disabled && disabled.Color == Color.FromRgb(0x88, 0x88, 0x88), "style trigger");
        window.MinimizeButton.IsEnabled = true;
        Check(ReferenceEquals(window.MinimizeButton.Foreground, replacementBrush), "trigger restores dynamic resource");
        var scrollBar = new ScrollBar { Style = (Style)window.HistoryLog.FindResource(typeof(ScrollBar)) };
        Check(scrollBar.ApplyTemplate(), "scrollbar template application");
        var track = scrollBar.Template.FindName("PART_Track", scrollBar) as Track;
        Check(track?.Thumb != null && track.Thumb.ApplyTemplate(), "nested Track.Thumb property template");
        Check(VisualTreeHelper.GetChild(track!.Thumb, 0) is Rectangle, "thumb template visual");
        window.MinimizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.WindowState == WindowState.Minimized, "event handler");
        var dialog = new VersionInfoDlg();
        Check(dialog.VersionStr.Text == MainWindow.VerStr && dialog.CopyrightStr.Text == MainWindow.CprStr, "inline names and code behind");
        Check(dialog.Resources["ThemeLinearBrush"] is LinearGradientBrush, "dialog resource");
        Check(dialog.btn.ApplyTemplate(), "dialog button template application");
        var border = VisualTreeHelper.GetChild(dialog.btn, 0) as Border;
        Check(border != null, "dialog template border");
        dialog.btn.Background = Brushes.Blue;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(ReferenceEquals(border!.Background, Brushes.Blue), "TemplateBinding follows control property");
        dialog.Close();
        window.Close();
        app.Shutdown();
        Console.WriteLine("NxConsole runtime checks passed.");
    }

    private static void CheckStartup()
    {
        var app = new App();
        Exception failure = null;
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                Check(app.MainWindow is MainWindow, "App startup creates MainWindow");
                Check(app.MainWindow.IsLoaded, "App startup loads MainWindow");
            }
            catch (Exception ex) { failure = ex; }
            app.Shutdown();
        }));
        app.Run();
        if (failure != null) throw failure;
        Console.WriteLine("NxConsole application startup check passed.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message + " failed.");
    }
}




