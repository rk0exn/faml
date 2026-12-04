using System.Windows;
using ModernWpf;

namespace Faml.ModernWpfChecks;

public partial class FamlWindow : Window, ICheckWindow
{
    public FamlWindow() => InitializeComponent();
    public int AccentClicks { get; private set; }
    public int ToggleCount { get; private set; }
    private void OnAccentClick(object sender, RoutedEventArgs e) => AccentClicks++;
    private void OnToggled(object sender, RoutedEventArgs e)
    {
        ToggleCount++;
        ThemeManager.Current.ApplicationTheme = DarkToggle.IsOn ? ApplicationTheme.Dark : ApplicationTheme.Light;
    }
}
