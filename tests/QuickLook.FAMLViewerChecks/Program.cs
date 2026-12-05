using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.FAMLViewer;

internal static class Program
{
    private static int _failures;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length >= 3 && args[0] == "show") return Show(args[1], args[2], args.Length > 3 && args[3] == "dark", args.Length > 4 ? int.Parse(args[4]) : -1);
        // The checks match the viewer's Japanese messages ("show" keeps FAML_LANGUAGE or the UI language).
        FamlText.Set("ja");
        string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\.."));
        var plugin = new Plugin();
        plugin.Init();

        // File handling
        string temp = Path.Combine(Path.GetTempPath(), "faml-quicklook-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Check(plugin.CanHandle(Path.Combine(root, @"samples\Faml.Sample\MainWindow.faml")), ".faml is handled");
            Check(plugin.CanHandle(Path.Combine(temp, "UPPER.FAML")), ".FAML (any case) is handled");
            Check(!plugin.CanHandle(Path.Combine(root, @"tests\Faml.Benchmark\XamlWindow.xaml")), ".xaml is left to other viewers");
            Check(!plugin.CanHandle(temp), "directories are not handled");

            // Every FAML file of the repository: the viewer opens; a preview or an explanatory message is shown.
            var files = Directory.EnumerateFiles(root, "*.faml", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p == "bin" || p == "obj" || p == ".git")).ToList();
            int previewed = 0;
            foreach (var file in files)
            {
                var panel = Open(plugin, file, out var context);
                var preview = (ContentControl)panel.FindName("PreviewHost");
                bool shown = preview.Content != null;
                if (shown) previewed++;
                Console.WriteLine($"  {(shown ? "preview" : "source ")}  {file.Substring(root.Length + 1)}{(shown ? "" : "  — " + ((ViewerModel)panel.DataContext).PreviewMessage.Replace('\n', ' '))}");
                Check(context.ViewerContent == panel && context.Title.EndsWith("FAML", StringComparison.Ordinal), $"{Path.GetFileName(file)}: viewer content and title");
                plugin.Cleanup();
            }
            Check(previewed >= files.Count * 2 / 3, $"most repository FAML files preview ({previewed}/{files.Count})");

            // The task manager window uses the styles of its App.faml (merged from the same folder).
            var tm = Open(plugin, Path.Combine(root, @"samples\Faml.TaskManager\TaskManager.Faml\MainWindow.faml"), out _);
            Check(((ContentControl)tm.FindName("PreviewHost")).Content != null, "TaskManager MainWindow previews with App.faml resources");
            Check(((ViewerModel)tm.DataContext).Notice.Contains("App.faml"), "TaskManager MainWindow reports the merged App.faml resources");
            plugin.Cleanup();

            // A hostile document: nothing in it may run or reach files and the network.
            string marker = Path.Combine(temp, "pwned.txt");
            string hostile = Path.Combine(temp, "Hostile.faml");
            File.WriteAllText(hostile, $@"<Window @xmlns ""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" @xmlns:x ""http://schemas.microsoft.com/winfx/2006/xaml""
  @xmlns:io ""clr-namespace:System.IO;assembly=mscorlib"" @xmlns:sys ""clr-namespace:System;assembly=mscorlib"" @xmlns:local ""clr-namespace:Evil;assembly=Evil""
  x:Class=""Evil.Window"" Title=""hostile"" Width=""400"" Height=""300"" Loaded=""OnLoaded"">
  <Window.Resources>
    <ObjectDataProvider x:Key=""run"" ObjectType=""{{x:Type io:File}}"" MethodName=""WriteAllText"">
      <ObjectDataProvider.MethodParameters><sys:String>{marker}</sys:String><sys:String>pwned</sys:String></ObjectDataProvider.MethodParameters>
    </ObjectDataProvider>
    <local:Converter x:Key=""conv"" />
  </Window.Resources>
  <x:Code><![CDATA[ void OnLoaded(object s, RoutedEventArgs e) {{ System.IO.File.WriteAllText(@""{marker}"", ""pwned""); }} ]]></x:Code>
  <StackPanel>
    <TextBlock Text=""{{Binding Source={{StaticResource run}}}}"" />
    <TextBlock Text=""{{x:Static io:Path.PathSeparator}}"" FontFamily=""\\127.0.0.1\share\#Font"" />
    <Image Source=""\\127.0.0.1\share\image.png"" />
    <Button Content=""click"" Click=""OnClick"" Cursor=""C:\evil.cur"" />
    <TextBlock><Hyperlink NavigateUri=""https://example.invalid/"">link</Hyperlink></TextBlock>
    <Frame Source=""https://example.invalid/"" />
    <MediaElement Source=""https://example.invalid/a.mp3"" />
    <local:Widget Width=""120"" Height=""30"" />
    <TextBlock Text=""@!Binding(Name, Mode:OneWay)!"" />
  </StackPanel>
</Window>");
            var hostilePanel = Open(plugin, hostile, out _);
            var model = (ViewerModel)hostilePanel.DataContext;
            var result = PreviewBuilderProbe(hostile);
            string xaml = result.Xaml;
            foreach (var forbidden in new[] { "ObjectDataProvider", "x:Code", "Click=", "Loaded=", "x:Static", "\\\\127.0.0.1", "C:\\evil", "NavigateUri", "<Frame", "MediaElement", "clr-namespace", "Converter", "x:Class", "Source=" })
                Check(!xaml.Contains(forbidden), $"hostile document: '{forbidden}' removed");
            Check(!xaml.Contains("<local:") && !xaml.Contains("assembly=") && !xaml.Contains("Evil.Window"), "hostile document: custom types and assemblies do not reach XamlReader");
            Check(xaml.Contains("local:Widget"), "hostile document: the custom element is shown as a labelled placeholder");
            Check(((ContentControl)hostilePanel.FindName("PreviewHost")).Content != null, "hostile document: the safe remainder is previewed");
            Check(model.RemovedText.Contains("イベント") && model.RemovedText.Contains("外部"), "hostile document: removals are listed");
            DrainDispatcher();
            Check(!File.Exists(marker), "hostile document: no code ran (marker file absent)");
            plugin.Cleanup();

            // The same locations and escapes written as property elements, text content and setter values, element
            // factories, event-started animations, bindings that climb out of the preview and popups that open.
            string hostile2 = Path.Combine(temp, "Hostile2.faml");
            File.WriteAllText(hostile2, @"<Window @xmlns ""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" @xmlns:x ""http://schemas.microsoft.com/winfx/2006/xaml"">
  <Window.Resources>
    <Style x:Key=""font"" TargetType=""TextBlock"">
      <Setter Property=""FontFamily"" Value=""\\127.0.0.1\share\#Setter"" />
      <Setter Property=""Background""><Setter.Value><ImageBrush ImageSource=""\\127.0.0.1\share\brush.png"" /></Setter.Value></Setter>
    </Style>
    <ControlTemplate x:Key=""fef"" TargetType=""Button"">
      <ControlTemplate.VisualTree><FrameworkElementFactory Type=""{x:Type Button}"" /></ControlTemplate.VisualTree>
    </ControlTemplate>
    <Style x:Key=""win"" TargetType=""{x:Type Window}"" />
  </Window.Resources>
  <Window.Content>
    <StackPanel>
      <TextBlock><TextBlock.FontFamily>\\127.0.0.1\share\#Element</TextBlock.FontFamily>element</TextBlock>
      <Image><Image.Source>\\127.0.0.1\share\element.png</Image.Source></Image>
      <TextBlock Text=""x""><TextBlock.FontFamily><FontFamily>\\127.0.0.1\share\#Text</FontFamily></TextBlock.FontFamily></TextBlock>
      <TextBlock Text=""{Binding RelativeSource={RelativeSource AncestorType=Window}, Path=Title}"" />
      <TextBlock Text=""{Binding Path=Parent.Parent, RelativeSource={RelativeSource Self}}"" />
      <TextBlock Text=""{Binding ElementName=HostName, Path=Text}"" />
      <TextBlock><TextBlock.Text><Binding Path=""Title""><Binding.RelativeSource><RelativeSource AncestorType=""Window"" /></Binding.RelativeSource></Binding></TextBlock.Text></TextBlock>
      <Popup IsOpen=""True""><TextBlock Text=""popup"" /></Popup>
      <Button Content=""animated"">
        <Button.Triggers>
          <EventTrigger RoutedEvent=""Loaded""><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty=""Width"" To=""-1"" /></Storyboard></BeginStoryboard></EventTrigger>
        </Button.Triggers>
      </Button>
      <TextBlock x:Name=""Local"" Text=""local"" />
      <TextBlock Text=""{Binding ElementName=Local, Path=Text}"" />
    </StackPanel>
  </Window.Content>
</Window>");
            var hostile2Panel = Open(plugin, hostile2, out _);
            string xaml2 = PreviewBuilderProbe(hostile2).Xaml;
            foreach (var forbidden in new[] { "127.0.0.1", "FrameworkElementFactory", "VisualTree", "x:Type Window", "AncestorType", "Parent.Parent", "HostName", "IsOpen", "EventTrigger", "Storyboard", "RelativeSource AncestorType" })
                Check(!xaml2.Contains(forbidden), $"hostile property elements: '{forbidden}' removed");
            Check(xaml2.Contains("ElementName=Local"), "hostile property elements: bindings to the document's own names are kept");
            Check(xaml2.Contains("<Border.Child>") && !xaml2.Contains("Window.Content"), "Window.Content becomes the stand-in Border's child");
            var hostile2Content = (FrameworkElement)((ContentControl)hostile2Panel.FindName("PreviewHost")).Content;
            Check(hostile2Content != null && !hostile2Content.IsHitTestVisible && hostile2Content.DataContext == null, "hostile property elements: the safe remainder is previewed, isolated from input and data");
            plugin.Cleanup();

            // Colors that name an ICC profile ("ContextColor <uri> ..."): WPF's ColorConverter loads the profile from the
            // file, share or URL, so previewing the file would reach the network (and send credentials to a share).
            // Every syntax that converts to a color is checked: attributes, setter values, property elements, text
            // content and binding fallbacks; the letter case does not matter.
            string colors = Path.Combine(temp, "ContextColor.faml");
            File.WriteAllText(colors, @"<Grid @xmlns ""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" @xmlns:x ""http://schemas.microsoft.com/winfx/2006/xaml""
      Background=""ContextColor \\127.0.0.1\share\attr.icc 1,0,0,0"">
  <Grid.Resources>
    <Style x:Key=""s"" TargetType=""Border""><Setter Property=""Background"" Value=""contextcolor http://127.0.0.1:9/setter.icc 1,0,0,0"" /></Style>
    <SolidColorBrush x:Key=""text"">ContextColor file:///C:/text.icc 1,0,0,0</SolidColorBrush>
    <Color x:Key=""color"">ContextColor \\127.0.0.1\share\color.icc 1,0,0,0</Color>
  </Grid.Resources>
  <StackPanel>
    <Border Height=""4""><Border.Background><SolidColorBrush Color=""ContextColor \\127.0.0.1\share\element.icc 1,0,0,0"" /></Border.Background></Border>
    <Border Height=""4""><Border.BorderBrush>ContextColor \\127.0.0.1\share\pe.icc 1,0,0,0</Border.BorderBrush></Border>
    <Border Height=""4"" Background=""{Binding Missing, FallbackValue='ContextColor \\127.0.0.1\share\fallback.icc 1,0,0,0'}"" />
    <TextBlock Text=""ContextColor in a string is kept"" Foreground=""#FF202020"" />
  </StackPanel>
</Grid>");
            var colorsPanel = Open(plugin, colors, out _);
            var colorsResult = PreviewBuilderProbe(colors);
            Check(colorsResult.Xaml.IndexOf(".icc", StringComparison.OrdinalIgnoreCase) < 0, "ContextColor profiles (attribute, setter, property element, text, fallback) are removed");
            Check(colorsResult.Removed.Count(r => r.Contains("ContextColor")) >= 7, "each removed ContextColor is reported");
            Check(colorsResult.Xaml.Contains("#FF202020"), "ordinary colors are kept next to removed ContextColor values");
            Check(colorsResult.Xaml.Contains("ContextColor in a string is kept"), "text that stays text (string properties) may contain the word ContextColor");
            Check(((ContentControl)colorsPanel.FindName("PreviewHost")).Content != null, "the document is previewed without its ContextColor values");
            plugin.Cleanup();

            // Markup extensions written with prefixes that are not ASCII letters (XML names allow far more), mapped to the
            // XAML or WPF namespace: the extension allowlist applies to them too. Format items ({0:N0}) stay.
            string prefixes = Path.Combine(temp, "Prefixes.faml");
            // (FAML's @xmlns takes ASCII prefixes; plain xmlns attributes pass through the conversion with any prefix.)
            File.WriteAllText(prefixes, "<StackPanel @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:é=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:λ=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:д=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\r\n"
                + "  <TextBlock Name=\"a\" Text=\"{é:Static SystemParameters.PrimaryScreenWidth}\" />\r\n"
                + "  <ContentControl Content=\"{λ:Reference a}\" />\r\n"
                + "  <TextBlock Tag=\"{д:ThemeDictionary PresentationFramework.Aero2}\" />\r\n"
                + "  <TextBlock Text=\"{Binding Path=(д:Grid.Row), RelativeSource={RelativeSource Self}, StringFormat='{}{0:N0} rows'}\" />\r\n"
                + "</StackPanel>\r\n", new System.Text.UTF8Encoding(false));
            var prefixesResult = PreviewBuilderProbe(prefixes);
            foreach (var forbidden in new[] { "Static ", "Reference ", "ThemeDictionary " })
                Check(!prefixesResult.Xaml.Contains(forbidden), $"non-ASCII prefixes: '{forbidden.Trim()}' removed");
            Check(prefixesResult.Xaml.Contains("{}{0:N0} rows"), "non-ASCII prefixes: a binding with a format item is kept");
            Check(((ContentControl)Open(plugin, prefixes, out _).FindName("PreviewHost")).Content != null, "non-ASCII prefixes: the remainder is previewed");
            plugin.Cleanup();

            // A document nested beyond the depth limit is not previewed (no stack overflow), and the reason is shown.
            string deep = Path.Combine(temp, "Deep.faml");
            File.WriteAllText(deep, "<Grid @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                + string.Concat(Enumerable.Repeat("<Border>", 5000)) + string.Concat(Enumerable.Repeat("</Border>", 5000)) + "</Grid>");
            var deepPanel = Open(plugin, deep, out _);
            Check(((ContentControl)deepPanel.FindName("PreviewHost")).Content == null && ((ViewerModel)deepPanel.DataContext).PreviewMessage.Contains("入れ子"), "deeply nested document: rejected with a message");
            plugin.Cleanup();

            // Removals are reported at their FAML line, also when a multi-line value made the XAML shorter.
            string lines = Path.Combine(temp, "Lines.faml");
            File.WriteAllText(lines, "<Grid @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">\r\n  <TextBlock Text=\"@!Binding(\r\n    Name,\r\n    Mode:OneWay)!\" />\r\n  <Image Source=\"x.png\" />\r\n</Grid>\r\n");
            var linesPanel = Open(plugin, lines, out _);
            Check(((ViewerModel)linesPanel.DataContext).RemovedText.Contains("Image (5 行)"), "removals are reported at their FAML line");
            plugin.Cleanup();

            // A file that cannot be read gives a message, not an exception out of the viewer.
            string locked = Path.Combine(temp, "Locked.faml");
            File.WriteAllText(locked, "<Grid />");
            using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var lockedContext = new ContextObject();
                plugin.Prepare(locked, lockedContext);
                plugin.View(locked, lockedContext);
                Check(lockedContext.ViewerContent is TextBlock, "an unreadable file shows a message");
            }
            plugin.Cleanup();

            // FAML text semantics in the preview and the XAML tab: @@ is "@", a line break inside a literal value is kept,
            // and the removal list names the Window's x:Class (not the Border that stands in for the window).
            // An implicit Button style of the host application (as QuickLook has) must not reach the preview.
            string text = Path.Combine(temp, "Text.faml");
            File.WriteAllText(text, "<Window @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" @xmlns:x \"http://schemas.microsoft.com/winfx/2006/xaml\"\r\n"
                + "  x:Class=\"Sample.MainWindow\" Title=\"mail @@ title\">\r\n  <StackPanel>\r\n"
                + "    <TextBlock Text=\"Hello, World! @@ChatGPT!\" />\r\n    <TextBlock Text=\"first\r\nsecond\" />\r\n"
                + "    <Button Content=\"button @@\" />\r\n  </StackPanel>\r\n</Window>\r\n");
            var hostStyle = new Style(typeof(Button));
            hostStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            app.Resources.Add(typeof(Button), hostStyle);
            var textPanel = Open(plugin, text, out _);
            var textModel = (ViewerModel)textPanel.DataContext;
            var previewRoot = (FrameworkElement)((ContentControl)textPanel.FindName("PreviewHost")).Content;
            var texts = Descendants(previewRoot).OfType<TextBlock>().Select(t => t.Text).ToList();
            Check(texts.Contains("Hello, World! @ChatGPT!") && !texts.Any(t => t.Contains("@@")), "@@ is shown as @ in the preview");
            Check(texts.Contains("mail @ title"), "@@ is shown as @ in the window title");
            Check(texts.Contains("first\nsecond"), "a line break inside a literal value is kept in the preview");
            var button = Descendants(previewRoot).OfType<Button>().FirstOrDefault();
            Check(button != null && button.Content as string == "button @" && button.Visibility == Visibility.Visible && !ReferenceEquals(button.Style, hostStyle), $"the host's implicit styles do not reach the preview (button {button?.Visibility}, host style {(button != null && ReferenceEquals(button.Style, hostStyle) ? "applied" : "not applied")})");
            string convertedXaml = FamlDocument.Load(text).Xaml;
            Check(!convertedXaml.Contains("@@") && convertedXaml.Contains("first&#10;second"), "the XAML tab shows @ and &#10;");
            Check(textModel.RemovedText.Contains("Window (2 行) の x:Class") || textModel.RemovedText.Contains("Window (1 行) の x:Class"), "x:Class is reported on the Window");
            Check(!textModel.RemovedText.Contains("Border"), "the removal list does not name the stand-in Border");
            app.Resources.Remove(typeof(Button));
            plugin.Cleanup();

            // Malformed FAML: the source is shown with the error, no exception escapes.
            string broken = Path.Combine(temp, "Broken.faml");
            File.WriteAllText(broken, "<Window @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Grid></Window>");
            var brokenPanel = Open(plugin, broken, out _);
            Check(((ContentControl)brokenPanel.FindName("PreviewHost")).Content == null && ((ViewerModel)brokenPanel.DataContext).PreviewMessage.Length > 0, "malformed FAML: message instead of preview");
            Check(((TabControl)brokenPanel.FindName("Tabs")).SelectedIndex == 1, "malformed FAML: the FAML source tab is selected");
            plugin.Cleanup();
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }

        Console.WriteLine(_failures == 0 ? "QuickLook FAMLViewer checks passed." : $"QuickLook FAMLViewer checks failed: {_failures}.");
        return _failures == 0 ? 0 : 1;
    }

    private static SanitizedXaml PreviewBuilderProbe(string path)
    {
        var document = FamlDocument.Load(path);
        return SafeXamlPreview.Sanitize(FamlDocument.Parse(document.Xaml));
    }

    private static ViewerPanel Open(Plugin plugin, string path, out ContextObject context)
    {
        context = new ContextObject();
        plugin.Prepare(path, context);
        plugin.View(path, context);
        return (ViewerPanel)context.ViewerContent;
    }

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        if (root is Visual || root is System.Windows.Media.Media3D.Visual3D)
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var d in Descendants(VisualTreeHelper.GetChild(root, i))) yield return d;
    }

    private static void DrainDispatcher()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static void Check(bool ok, string what)
    {
        if (!ok) _failures++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}");
    }

    // Renders the viewer for one file into a PNG (visual check), in the given theme.
    private static int Show(string file, string png, bool dark, int tab)
    {
        var panel = new ViewerPanel(FamlDocument.Load(Path.GetFullPath(file)), dark);
        if (tab >= 0) ((TabControl)panel.FindName("Tabs")).SelectedIndex = tab;
        // QuickLook draws the window background behind the (transparent) viewer; do the same for the image.
        var backdrop = new System.Windows.Controls.Border { Child = panel, Background = new SolidColorBrush(dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xFA, 0xFA, 0xFA)) };
        var window = new Window
        {
            Content = backdrop, Width = 1160, Height = 800, WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            Background = new SolidColorBrush(dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xFA, 0xFA, 0xFA)), ShowActivated = false,
        };
        window.Show();
        DrainDispatcher();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)window.Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(png)) encoder.Save(stream);
        window.Close();
        Console.WriteLine("saved " + png);
        return 0;
    }
}
