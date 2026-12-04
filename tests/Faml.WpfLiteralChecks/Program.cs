class FamlException(string message) : Exception(message);
class Program
{
    static void Eq(string actual, string expected) { if (actual != expected) throw new Exception($"{actual} != {expected}"); }
    static void Main()
    {
        using var types = new ReflectionTypeSystem(ReflectionTypeSystem.InstalledWpfReferences());
        const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        FamlType T(string name) => types.FindInXmlns(P, name) ?? throw new Exception("type not found: " + name);
        // Converts the value of an ordinary or attached property exactly as the compiler does.
        string V(string owner, string property, string text)
        {
            var o = T(owner);
            if (o.Property(property) is { } p) return WpfValues.Convert(types, p.Type, p.Converter, text, property);
            var get = o.StaticMethod("Get" + property, 1) ?? throw new Exception("no property " + owner + "." + property);
            return WpfValues.Convert(types, get.ReturnType!, get.Converter, text, property);
        }
        // Types come from [XmlnsDefinition] of the WPF assemblies (no per-type table).
        Eq(T("Track").CSharp, "global::System.Windows.Controls.Primitives.Track");
        Eq(T("DropShadowEffect").CSharp, "global::System.Windows.Media.Effects.DropShadowEffect");
        Eq(T("WindowChrome").CSharp, "global::System.Windows.Shell.WindowChrome");
        Eq(T("Storyboard").CSharp, "global::System.Windows.Media.Animation.Storyboard");
        // Conversions follow the property type and its [TypeConverter].
        Eq(V("Border", "Background", "#2fff"), "new global::System.Windows.Media.SolidColorBrush(global::System.Windows.Media.Color.FromArgb(0x22, 0xff, 0xff, 0xff))");
        Eq(V("Border", "Background", "red"), "global::System.Windows.Media.Brushes.Red");
        Eq(V("SolidColorBrush", "Color", "#0F8"), "global::System.Windows.Media.Color.FromArgb(0xFF, 0x00, 0xFF, 0x88)");
        Eq(V("Border", "BorderThickness", "0,1"), "new global::System.Windows.Thickness(0d, 1d, 0d, 1d)");
        Eq(V("Border", "Margin", "1in"), "new global::System.Windows.Thickness(96d, 96d, 96d, 96d)");
        Eq(V("RowDefinition", "Height", "*"), "new global::System.Windows.GridLength(1d, global::System.Windows.GridUnitType.Star)");
        Eq(V("RowDefinition", "Height", "Auto"), "global::System.Windows.GridLength.Auto");
        Eq(V("Border", "Height", "32"), "32d");
        Eq(V("Border", "Width", "Auto"), "double.NaN");                // LengthConverter on FrameworkElement.Width
        Eq(V("TextBlock", "FontSize", "12pt"), "16d");                 // FontSizeConverter
        Eq(V("TextOptions", "TextFormattingMode", "Display"), "global::System.Windows.Media.TextFormattingMode.Display");
        Eq(V("Grid", "Row", "2"), "2");
        Eq(V("TextBlock", "FontWeight", "semibold"), "global::System.Windows.FontWeights.SemiBold");
        Eq(V("KeyBinding", "Key", "F5"), "global::System.Windows.Input.Key.F5");
        Eq(V("KeyBinding", "Modifiers", "Control, Shift"), "(global::System.Windows.Input.ModifierKeys.Control | global::System.Windows.Input.ModifierKeys.Shift)");
        Eq(V("DataGridTextColumn", "Width", "2*"), "new global::System.Windows.Controls.DataGridLength(2d, global::System.Windows.Controls.DataGridLengthUnitType.Star)");
        Eq(V("Button", "Command", "Copy"), "global::System.Windows.Input.ApplicationCommands.Copy");
        Eq(V("ToggleButton", "IsChecked", "True"), "true");             // Nullable<bool>
        Eq(V("Storyboard", "Duration", "0:0:0.5"), "new global::System.Windows.Duration(new global::System.TimeSpan(5000000L))");
        Eq(V("Path", "Data", "M0,0 L1,1"), "((global::System.Windows.Media.Geometry)new global::System.Windows.Media.GeometryConverter().ConvertFromInvariantString(\"M0,0 L1,1\"))");
        try { V("SolidColorBrush", "Color", "#XYZ"); throw new Exception("invalid color accepted"); } catch (FamlException) { }
        try { V("Border", "Opacity", "abc"); throw new Exception("invalid number accepted"); } catch (FamlException) { }
        try { V("Grid", "Visibility", "Hidden2"); throw new Exception("invalid enum accepted"); } catch (FamlException) { }
        Console.WriteLine("WpfLiteral checks passed");
    }
}
