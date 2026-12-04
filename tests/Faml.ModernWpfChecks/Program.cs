using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ModernWpf;
using ModernWpf.Controls;
using ModernWpf.Controls.Primitives;

namespace Faml.ModernWpfChecks;

public interface ICheckWindow { int AccentClicks { get; } int ToggleCount { get; } }

public sealed class Model : INotifyPropertyChanged
{
    private string _userName = "FAML";
    public string UserName { get => _userName; set { _userName = value; PropertyChanged?.Invoke(this, new(nameof(UserName))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class Program
{
    [STAThread]
    public static int Main()
    {
        try
        {
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown; // the checks open and close several windows
            Check(app.Resources.MergedDictionaries.Count == 2, "App.faml merged dictionaries");
            Check(app.Resources.MergedDictionaries[0] is ThemeResources { RequestedTheme: ApplicationTheme.Light }, "ThemeResources RequestedTheme=Light");
            Check(app.Resources.MergedDictionaries[1] is XamlControlsResources, "XamlControlsResources");
            Check(app.Resources["FamlCardBrush"] is SolidColorBrush b && b.Color == Color.FromArgb(0xFF, 0x00, 0x78, 0xD4), "keyed resource next to merged dictionaries");

            // XAML first, then FAML: neither window benefits from state left by the other.
            var xaml = Run(new XamlWindow(), "XAML");
            var faml = Run(new FamlWindow(), "FAML");
            foreach (var key in faml.Keys)
                Check(Equals(faml[key], xaml[key]), $"FAML and XAML agree on {key}: {faml[key]} / {xaml[key]}");
            Console.WriteLine($"ModernWpf FAML checks passed ({faml.Count} observations identical to XAML).");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }

    private static Dictionary<string, object?> Run(Window w, string label)
    {
        var o = new Dictionary<string, object?>();
        var model = new Model();
        w.DataContext = model;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -20000; w.Top = -20000; w.ShowActivated = false; w.ShowInTaskbar = false;
        T Named<T>(string name) where T : class => w.FindName(name) as T ?? throw new Exception($"{label}: named element {name} is not a {typeof(T).Name}");

        var root = Named<SimpleStackPanel>("Root");
        var heading = Named<TextBlock>("Heading");
        var accent = Named<Button>("AccentButton");
        var toggle = Named<ToggleSwitch>("DarkToggle");
        var number = Named<NumberBox>("Number");
        var nameBox = Named<TextBox>("NameBox");
        var card = Named<Border>("Card");
        var app = Application.Current;

        Check(WindowHelper.GetUseModernWindowStyle(w), $"{label}: WindowHelper.UseModernWindowStyle");
        Check(ReferenceEquals(accent.Style, app.FindResource("AccentButtonStyle")), $"{label}: AccentButtonStyle");
        Check(ReferenceEquals(heading.Style, app.FindResource("TitleTextBlockStyle")), $"{label}: TitleTextBlockStyle");
        Check(ControlHelper.GetPlaceholderText(nameBox) == "Your name", $"{label}: ControlHelper.PlaceholderText");

        w.Show();
        w.UpdateLayout();
        Check(w.Template != null && w.Style != null, $"{label}: ModernWpf window style applied");
        Check(toggle.Template != null && number.Template?.FindName("InputBox", number) != null, $"{label}: ModernWpf control templates");
        Check(nameBox.Text == "FAML", $"{label}: TwoWay Binding (source to target)");
        nameBox.Text = "edited";
        BindingOperations.GetBindingExpression(nameBox, TextBox.TextProperty)!.UpdateSource();
        Check(model.UserName == "edited", $"{label}: TwoWay Binding (target to source)");

        ((IInvokeProvider)new ButtonAutomationPeer(accent).GetPattern(PatternInterface.Invoke)!).Invoke();
        var lightCard = ((SolidColorBrush)card.Background!).Color;
        toggle.IsOn = true;
        w.UpdateLayout();
        var darkCard = ((SolidColorBrush)card.Background!).Color;
        Check(ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark, $"{label}: Toggled handler switched the theme");
        Check(lightCard != darkCard, $"{label}: DynamicResource follows the theme ({lightCard} -> {darkCard})");
        toggle.IsOn = false;
        w.UpdateLayout();
        var check = (ICheckWindow)w;

        o["root.Spacing"] = root.Spacing;
        o["root.Margin"] = root.Margin;
        o["root.Children"] = string.Join(",", root.Children.Cast<UIElement>().Select(c => c.GetType().Name));
        o["window.Title"] = w.Title; o["window.Width"] = w.Width; o["window.Height"] = w.Height;
        o["window.Style"] = w.Style; o["window.Template"] = w.Template;
        o["heading.Text"] = heading.Text;
        o["accent.Content"] = accent.Content; o["accent.Clicks"] = check.AccentClicks;
        o["toggle.Header"] = toggle.Header; o["toggle.Toggled"] = check.ToggleCount; o["toggle.IsOn"] = toggle.IsOn;
        o["number.Header"] = number.Header; o["number.Value"] = number.Value; o["number.Minimum"] = number.Minimum; o["number.Maximum"] = number.Maximum;
        o["number.SpinButtonPlacementMode"] = number.SpinButtonPlacementMode;
        o["nameBox.Header"] = ControlHelper.GetHeader(nameBox); o["nameBox.Placeholder"] = ControlHelper.GetPlaceholderText(nameBox);
        o["card.Padding"] = card.Padding; o["card.Background.light"] = lightCard; o["card.Background.dark"] = darkCard;
        o["cardText.Foreground"] = ((SolidColorBrush)Named<TextBlock>("CardText").Foreground).Color;
        w.Close();
        return o;
    }

    // Lets WPF run its queued work (Loaded, layout, resource updates) exactly as a running application would.
    private static void Pump()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new Exception("check failed: " + what);
    }
}
