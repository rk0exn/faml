using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shell;
using Faml.RuntimeChecks;
using Faml.Sample;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var window = new MainWindow();
        Check(window.Title == "FAML sample", "Window properties");
        Check(window.Content is StackPanel, "Root content");
        var panel = (StackPanel)window.Content;
        Check(panel.Children.Count == 2, "Child count");
        var bound = panel.Children[0] as TextBlock ?? throw new Exception("First child type");
        var literal = panel.Children[1] as TextBlock ?? throw new Exception("Second child type");
        Check(literal.Text == "Hello, World! @ChatGPT!", "At-sign escape");
        var binding = BindingOperations.GetBindingExpression(bound, TextBlock.TextProperty);
        Check(binding != null && binding.ParentBinding.Mode == BindingMode.OneWay, "OneWay binding");
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(bound.Text == "FAML sample", "Initial binding value");
        window.Title = "Changed";
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Check(bound.Text == "Changed", "Updated binding value");
        var chromeWindow = new ChromeWindow();
        var chrome = WindowChrome.GetWindowChrome(chromeWindow);
        Check(chrome != null && chrome.CaptionHeight == 32 && chrome.GlassFrameThickness == new Thickness(0) && chrome.UseAeroCaptionButtons, "WindowChrome property element");
        Check(chromeWindow.Content is Grid, "Grid content");
        var grid = (Grid)chromeWindow.Content;
        Check(grid.Children.Count == 2 && ReferenceEquals(grid.Children[0], chromeWindow.Message), "Named element");
        Check(chromeWindow.Lines.Text == "first line\nsecond line", "Line break inside a literal attribute value is kept (CRLF/LF -> LF)");
        var toolTip = BindingOperations.GetBindingExpression(chromeWindow.Lines, FrameworkElement.ToolTipProperty);
        Check(toolTip != null && toolTip.ParentBinding.Path.Path == "Title", "Line breaks inside a markup extension only format it");
        Check(ReferenceEquals(chromeWindow.FindName("Message"), chromeWindow.Message), "Name scope");
        Check(Grid.GetRow(chromeWindow.Message) == 0 && chromeWindow.Message.Text == "Hello @@test", "Attached property and escaped text");
        // Lazy resources: entries are created on first lookup and behave like ordinary dictionary values.
        var resourcesWindow = new ResourcesWindow();
        Check(resourcesWindow.Resources.GetType().Name == "__FamlResources", "Lazy resource dictionary");
        Check(resourcesWindow.Resources["Size"] is double size && size == 14, "Text content resource");
        Check(resourcesWindow.Plain.Padding == new Thickness(7) && resourcesWindow.Plain.Background is SolidColorBrush accent && accent.Color == System.Windows.Media.Color.FromRgb(0x00, 0x78, 0xD4), "Implicit style with BasedOn and StaticResource");
        var palette = (ResourceDictionary)resourcesWindow.Resources["Palette"];
        var copy = new ResourceDictionary();
        foreach (System.Collections.DictionaryEntry entry in palette) copy[entry.Key] = entry.Value;
        Check(copy["P1"] is SolidColorBrush && copy["P2"] is SolidColorBrush, "Enumerated lazy entries are created values");
        Check(System.Linq.Enumerable.All(System.Linq.Enumerable.Cast<object>(palette.Values), v => v is SolidColorBrush), "Values of a lazy dictionary are created values");
        resourcesWindow.Templated.ApplyTemplate();
        var root = resourcesWindow.Templated.Template.FindName("Root", resourcesWindow.Templated) as Grid;
        Check(root != null && root.ColumnDefinitions.Count == 2 && root.ColumnDefinitions[0].Width == new GridLength(20), "Template collections (Grid.ColumnDefinitions) through the per-instance initializer");
        resourcesWindow.Close();
        chromeWindow.Close();
        window.Close();
        Console.WriteLine("FAML runtime checks passed.");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name + " failed");
    }
}



