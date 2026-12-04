using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace XamlUpgrade
{
    /// <summary>Run by App once the startup window is idle; the exit code is the result.</summary>
    internal static class Checks
    {
        public static int Run(App app)
        {
            var failures = new List<string>();
            Action<bool, string> check = (ok, what) => { if (!ok) failures.Add(what); };

            // Which compiler built each class: FAML's InitializeComponent keeps __famlInitialized, XAML's _contentLoaded.
            check(IsFaml(typeof(App)), "App is upgraded to FAML");
            check(IsFaml(typeof(MainWindow)), "MainWindow is upgraded to FAML");
            check(IsFaml(typeof(Views.Badge)), "Views/Badge is upgraded to FAML");
            check(!IsFaml(typeof(Views.HelpPage)), "Views/HelpPage (loaded by URI) stays XAML");
            check(!IsFaml(typeof(Legacy.LocalizedWindow)), "Legacy/LocalizedWindow (x:Uid) stays XAML");
            var baml = BamlResources();
            string listed = string.Join(", ", baml.OrderBy(b => b));
            check(!baml.Contains("app.baml") && !baml.Contains("mainwindow.baml") && !baml.Contains("views/badge.baml"), "no BAML for the upgraded files (BAML: " + listed + ")");
            check(baml.Contains("views/helppage.baml") && baml.Contains("legacy/localizedwindow.baml") && baml.Contains("themes/colors.baml"), "BAML for the files that stay XAML (BAML: " + listed + ")");

            // The application behaves as its XAML does.
            var window = app.MainWindow as MainWindow;
            check(window != null && window.IsLoaded, "StartupUri shows MainWindow");
            if (window != null)
            {
                check(window.Title == "Upgrade @ check", "literal @ in an attribute");
                check(window.Greeting.Text == "Hello @world", "literal @ in a text property");
                check(window.Mail.Text == "mail@@example @x", "literal @ in text content");
                check((string)window.Mail.ToolTip == "first                    second", "line break in an attribute value (XML normalization)");
                check((string)window.Plain.Content == "Plain text", "text content of a ContentControl");
                var parsed = (System.Windows.Controls.TextBlock)System.Windows.Markup.XamlReader.Parse(
                    "<TextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>Hello <Bold>bold</Bold> world<LineBreak/>  next   line </TextBlock>");
                string rich = Flatten(window.Rich.Inlines), expected = Flatten(parsed.Inlines);
                check(rich == expected, "inline text content as XAML reads it ('" + rich + "' / '" + expected + "')");
                check(window.Greeting.FontWeight == FontWeights.Bold, "StaticResource style of the application");
                var accent = window.Accent.Background as SolidColorBrush;
                check(accent != null && accent.Color == Color.FromRgb(0x22, 0x66, 0xCC), "brush from the merged dictionary");
                FieldInfo publicField = typeof(MainWindow).GetField("Accent"), internalField = typeof(MainWindow).GetField("Greeting", BindingFlags.Instance | BindingFlags.NonPublic);
                check(publicField != null && publicField.IsPublic && internalField != null && internalField.IsAssembly, "x:FieldModifier and the default internal x:Name field");
                check(typeof(MainWindow).IsPublic, "the class is public");
                check(window.Input.Text == "Ada", "Binding to the DataContext set in the code-behind");
                window.GreetButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                check(window.Clicks == 1 && window.Greeting.Text == "Clicked", "Click handler in the code-behind");
                check(window.Badge.Caption.Text == "FAML", "property of a user control of this project");
                check(window.FindName("GreetButton") == window.GreetButton, "x:Name in the window's name scope");
            }
            var help = (Views.HelpPage)Application.LoadComponent(new Uri("Views/HelpPage.xaml", UriKind.Relative));
            check(help.HelpBadge.Caption.Text == "help", "XAML page (BAML) using an upgraded user control");
            var localized = new Legacy.LocalizedWindow();
            check(localized.Message.Text == "Hello" && localized.Message.Uid == "Message", "window that stays XAML");
            localized.Close();

            string runtime = typeof(object).Assembly.GetName().Name == "mscorlib" ? ".NET Framework" : ".NET";
            foreach (string failure in failures) Console.WriteLine("FAIL  " + failure);
            Console.WriteLine(failures.Count == 0 ? "XAML upgrade checks passed (" + runtime + ")" : "XAML upgrade checks failed (" + runtime + ")");
            return failures.Count == 0 ? 0 : 1;
        }

        // The inline structure as text: [Run text], <LineBreak>, Span(...).
        private static string Flatten(System.Windows.Documents.InlineCollection inlines)
        {
            var text = new System.Text.StringBuilder();
            foreach (var inline in inlines)
            {
                var run = inline as System.Windows.Documents.Run;
                var span = inline as System.Windows.Documents.Span;
                if (run != null) text.Append('[').Append(run.Text).Append(']');
                else if (span != null) text.Append(span.GetType().Name).Append('(').Append(Flatten(span.Inlines)).Append(')');
                else text.Append('<').Append(inline.GetType().Name).Append('>');
            }
            return text.ToString();
        }

        private static bool IsFaml(Type type)
        {
            return type.GetField("__famlInitialized", BindingFlags.Instance | BindingFlags.NonPublic) != null;
        }

        private static HashSet<string> BamlResources()
        {
            var assembly = typeof(Checks).Assembly;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources"))
            {
                if (stream == null) return names;
                using (var reader = new ResourceReader(stream))
                    foreach (DictionaryEntry entry in reader)
                        if (((string)entry.Key).EndsWith(".baml", StringComparison.OrdinalIgnoreCase)) names.Add((string)entry.Key);
            }
            return names;
        }
    }
}
