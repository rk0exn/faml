using System.Xml.Linq;
using Faml.VisualStudio;

// The checks match the English messages.
FamlText.Set("en");

// Verifies that the Visual Studio "Convert to XAML-compatible syntax" rewrite is semantics-preserving:
// for every .faml file in the repository the converted file must be well-formed XML, contain no
// FAML-only syntax, and compile to exactly the same generated code with the same backend.
string root = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "../../../../.."));
var files = Directory.EnumerateFiles(root, "*.faml", SearchOption.AllDirectories)
    .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj" or ".git" or "legacy-nx-probe"))
    .OrderBy(f => f, StringComparer.Ordinal).ToList();
int failures = 0, converted = 0;
foreach (var file in files)
{
    string rel = Path.GetRelativePath(root, file);
    string backend = rel.Contains("FSharpChecks", StringComparison.OrdinalIgnoreCase) ? "wpf-fsharp" : "wpf";
    string source = File.ReadAllText(file);
    // Visual Studio project templates: substitute the template parameter so the template markup itself is checked.
    if (rel.Contains("ProjectTemplates", StringComparison.Ordinal)) source = source.Replace("$safeprojectname$", "TemplateCheck", StringComparison.Ordinal);
    try
    {
        var conversion = FamlXamlSyntax.Convert(source);
        string xaml = conversion.Xaml;
        // Position map used by the Visual Studio preview, diagnostics and IntelliSense: every verbatim FAML
        // character maps to the same character in the XAML, and back to its original offset.
        for (int i = 0; i < source.Length; i++)
        {
            if (!conversion.IsVerbatim(i)) continue;
            int x = conversion.ToXaml(i);
            if (x >= xaml.Length || xaml[x] != source[i] || conversion.ToFaml(x) != i)
                throw new Exception($"Position map is wrong at FAML offset {i}.");
        }
        if (conversion.ToXaml(source.Length) != xaml.Length) throw new Exception("Position map is wrong at the end of the text.");
        if (xaml.Contains("@xmlns", StringComparison.Ordinal) || xaml.Contains("\"@!", StringComparison.Ordinal))
            throw new Exception("FAML-only syntax remains after conversion.");
        XDocument.Parse(xaml);
        // Converting the result again changes nothing, except that a literal "@@" in the XAML (written "@@@@" in FAML)
        // would be read as the FAML escape again: the conversion decodes @@ as the compiler does.
        if (!xaml.Contains("@@", StringComparison.Ordinal) && FamlXamlSyntax.ToXamlCompatible(xaml) != xaml) throw new Exception("Conversion is not idempotent.");
        if (source.Contains("@@@@", StringComparison.Ordinal) && !xaml.Contains("@@", StringComparison.Ordinal)) throw new Exception("@@@@ must become @@ in the XAML.");
        if (rel.Replace('\\', '/') == "tests/Faml.SourceGeneratorDiagnostics/Invalid.faml")
        {
            // This is an intentional negative fixture: both representations must retain the
            // unsupported extension and be rejected with the intended diagnostic.
            foreach (string invalid in new[] { source, xaml })
            {
                try { Compile(backend, invalid); throw new Exception("Expected unsupported markup diagnostic was not reported."); }
                catch (FamlException ex) when (ex.Message.Contains("Unsupported markup extension '{Unsupported}'", StringComparison.Ordinal)) { }
            }
            Console.WriteLine($"ok   [invalid] {rel} (unsupported markup rejected)");
            continue;
        }
        // The XAML is compiled as FAML again: its literal "@" is written "@@" there (the FAML escape the conversion decoded).
        string expected = Compile(backend, source), actual = Compile(backend, xaml.Replace("@", "@@"));
        if (expected != actual) throw new Exception("Generated code differs after conversion.");
        if (xaml != source) converted++;
        Console.WriteLine($"ok   [{backend}] {rel}{(xaml != source ? " (converted)" : "")}");
    }
    catch (Exception ex) { failures++; Console.WriteLine($"FAIL [{backend}] {rel}: {ex.Message}"); }
}
if (files.Count == 0) { Console.WriteLine("No .faml files found."); return 1; }

// IntelliSense: context detection and the WPF items offered by the built-in completion.
void CheckCompletion(string text, FamlCompletionKind kind, string element, string expectedItem)
{
    int position = text.IndexOf('|');
    text = text.Remove(position, 1);
    var actual = FamlBuiltInCompletion.Classify(text, position, out var actualElement, out var parent);
    int word = position;
    while (word > 0 && FamlMarkup.IsNameChar(text[word - 1])) word--;
    var items = FamlBuiltInCompletion.Items(actual, actualElement, parent, text.Substring(word, position - word), FamlTypeCatalog.Default, null).ToList();
    bool ok = actual == kind && actualElement == element && (expectedItem == null ? items.Count == 0 || kind != FamlCompletionKind.None : items.Contains(expectedItem));
    if (!ok) { failures++; Console.WriteLine($"FAIL completion {text}: {actual} {actualElement} ({items.Count} items)"); }
    else Console.WriteLine($"ok   completion {kind} {element} -> {expectedItem ?? "(none)"} ({items.Count} items)");
}
CheckCompletion("<Grid>\n  <But|", FamlCompletionKind.Element, null, "Button");
CheckCompletion("<Grid>\n  <Button Grid.Ro|", FamlCompletionKind.Attribute, "Button", "Grid.Row");
CheckCompletion("<Grid>\n  <Button Cl|", FamlCompletionKind.Attribute, "Button", "Click");
CheckCompletion("<Grid>\n  <Button Content|", FamlCompletionKind.Attribute, "Button", "Content");
CheckCompletion("<Grid>\n  <Button x:Na|", FamlCompletionKind.Attribute, "Button", "x:Name");
CheckCompletion("<Grid>\n  <TextBlock Text=\"@!Binding(Ti|", FamlCompletionKind.None, null, null);
CheckCompletion("<Grid>\n  <Button />\n  te|", FamlCompletionKind.None, null, null);
CheckCompletion("<Grid>\n  </Gr|", FamlCompletionKind.EndTag, "Grid", "Grid");
CheckCompletion("<Grid>\n  <StackPanel>\n    <Button/>\n    </|", FamlCompletionKind.EndTag, "StackPanel", "StackPanel");
CheckCompletion("<Grid>\n  <StackPanel></StackPanel>\n  </|", FamlCompletionKind.EndTag, "Grid", "Grid");
CheckCompletion("<ResourceDictionary>\n  <Res|", FamlCompletionKind.Element, null, "ResourceDictionary.MergedDictionaries");
CheckCompletion("<Window>\n  <Grid.Col|", FamlCompletionKind.Element, null, "Grid.ColumnDefinitions");
CheckCompletion("<Grid>\n  <!-- <But| -->", FamlCompletionKind.None, null, null);
CheckCompletion("<Grid Tag=\"a>b\" Mar|", FamlCompletionKind.Attribute, "Grid", "Margin");

// Typing aids: the end tag inserted after '>', Enter between tags, and automatic indentation.
void CheckEditor(string name, bool ok, string detail) { if (!ok) { failures++; Console.WriteLine($"FAIL editor {name}: {detail}"); } else Console.WriteLine($"ok   editor {name}"); }
string Close(string text) => FamlMarkup.ClosingTagFor(text, text.LastIndexOf('>'));
CheckEditor("close tag after >", Close("<Grid>\n  <ResourceDictionary>") == "ResourceDictionary", Close("<Grid>\n  <ResourceDictionary>"));
CheckEditor("close tag after attributes", Close("<Grid>\n  <Border Tag=\"a>b\" Margin=\"1\">") == "Border", Close("<Grid>\n  <Border Tag=\"a>b\" Margin=\"1\">"));
CheckEditor("no close tag for />", Close("<Grid>\n  <Border />") == null, "");
CheckEditor("no close tag for an end tag", Close("<Grid></Grid>") == null, "");
CheckEditor("no close tag inside a value", FamlMarkup.ClosingTagFor("<Grid Tag=\"a>b\"/>", 11) == null, "");
CheckEditor("no duplicate close tag", FamlMarkup.ClosingTagFor("<Grid></Grid>", 5) == null, "");
CheckEditor("no close tag in a comment", Close("<Grid>\n  <!-- <Border>") == null, "");
CheckEditor("Enter between tags", FamlMarkup.ExpandableTagAt("<Grid>\n  <Border></Border>\n</Grid>", 17) == 9, FamlMarkup.ExpandableTagAt("<Grid>\n  <Border></Border>\n</Grid>", 17).ToString());
int? Indent(string text) => FamlMarkup.DesiredIndentation(text.Replace("|", ""), text.IndexOf('|'), 2, 4);
CheckEditor("indent inside element", Indent("<Grid>\n  <StackPanel>\n|") == 4, Indent("<Grid>\n  <StackPanel>\n|").ToString());
CheckEditor("indent after closed child", Indent("<Grid>\n  <StackPanel>\n    <Button/>\n  </StackPanel>\n|") == 2, "");
CheckEditor("indent of an end tag", Indent("<Grid>\n  <StackPanel>\n    <Button/>\n|</StackPanel>") == 2, Indent("<Grid>\n  <StackPanel>\n    <Button/>\n|</StackPanel>").ToString());
CheckEditor("indent of attributes", Indent("<Grid>\n  <Button Content=\"a\"\n|") == 10, Indent("<Grid>\n  <Button Content=\"a\"\n|").ToString());
CheckEditor("indent at top level", Indent("<Grid/>\n|") == 0, "");

// Diagnostics while typing: unknown types, properties, events and property elements; nothing for valid markup.
const string P = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
void CheckDiagnostics(string name, string xaml, params string[] expected)
{
    var found = FamlValidator.Validate(xaml, FamlTypeCatalog.Default).Select(d => d.Message).ToList();
    bool ok = expected.Length == 0 ? found.Count == 0 : found.Count == expected.Length && expected.All(e => found.Any(f => f.Contains(e)));
    if (!ok) { failures++; Console.WriteLine($"FAIL diagnostics {name}: {string.Join(" | ", found)}"); }
    else Console.WriteLine($"ok   diagnostics {name} ({found.Count})");
}
CheckDiagnostics("valid markup", $"<Window {P} xmlns:sys=\"clr-namespace:System;assembly=mscorlib\" xmlns:local=\"clr-namespace:App\" x:Class=\"App.W\"><Window.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries/><sys:String x:Key=\"s\">a</sys:String></ResourceDictionary></Window.Resources><Grid Grid.Row=\"1\" Loaded=\"OnLoaded\" TextElement.Foreground=\"Red\" Mouse.MouseDown=\"OnDown\"><local:Custom Anything=\"1\"/><Button Button.Click=\"OnClick\"/></Grid></Window>");
CheckDiagnostics("unknown property", $"<Grid {P}><Button Colour=\"Red\"/></Grid>", "'Button' has no property or event 'Colour'");
CheckDiagnostics("unknown type", $"<Grid {P}><Gird/></Grid>", "Unknown type 'Gird'");
CheckDiagnostics("unknown property element", $"<ResourceDictionary {P}><ResourceDictionary.MergedDictionary/></ResourceDictionary>", "'ResourceDictionary' has no property 'MergedDictionary'");
CheckDiagnostics("unknown attached property", $"<Grid {P}><Button Grid.Rows=\"1\"/></Grid>", "'Grid' has no attachable property or event 'Rows'");
CheckDiagnostics("ignorable namespaces", $"<Grid {P} xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:faml=\"urn:faml\" mc:Ignorable=\"d faml\" d:DesignWidth=\"10\"><Border faml:Defer=\"True\"/></Grid>");
// Every FAML file of the repository is free of name diagnostics (no false positives).
foreach (var file in files.Where(f => !f.Contains("SourceGeneratorDiagnostics", StringComparison.Ordinal)))
{
    var conversion = FamlXamlSyntax.Convert(File.ReadAllText(file));
    var catalog = FamlTypeCatalog.ForDocument(file);   // the project's references after a generated-file build, else the runtime
    var found = FamlValidator.Validate(conversion.Xaml, catalog);
    if (catalog != FamlTypeCatalog.Default) Console.WriteLine($"ok   diagnostics {Path.GetRelativePath(root, file)} against {Path.GetRelativePath(root, catalog.Source)}");
    if (found.Count > 0) { failures++; Console.WriteLine($"FAIL diagnostics {Path.GetRelativePath(root, file)}: {string.Join(" | ", found.Select(d => $"{d.Line}:{d.Column} {d.Message}"))}"); }
}
Console.WriteLine($"ok   diagnostics: repository FAML files checked against {FamlTypeCatalog.Default.Source}");
// A control library's types are checked too, with the project's references (after a generated-file build).
string modernWpf = Path.Combine(root, "tests", "Faml.ModernWpfChecks", "FamlWindow.faml");
if (FamlTypeCatalog.ForDocument(modernWpf) is var libraryCatalog && libraryCatalog != FamlTypeCatalog.Default)
{
    const string Ui = "xmlns:ui=\"http://schemas.modernwpf.com/2019\"";
    var found = FamlValidator.Validate($"<Grid {P} {Ui}><ui:SimpleStackPanel Spacing=\"4\" ui:ControlHelper.Header=\"h\"/><ui:SimpleStackPanel Spacng=\"4\"/><ui:NoSuchControl/></Grid>", libraryCatalog).Select(d => d.Message).ToList();
    bool ok = found.Count == 2 && found.Any(f => f.Contains("'SimpleStackPanel' has no property or event 'Spacng'")) && found.Any(f => f.Contains("Unknown type 'NoSuchControl'"));
    if (!ok) { failures++; Console.WriteLine($"FAIL diagnostics control library: {string.Join(" | ", found)}"); }
    else Console.WriteLine("ok   diagnostics control library (ModernWpf) types and properties");
}

// Designer edits: a change of the generated XAML is mapped back to FAML; the new FAML must convert to exactly the edited XAML.
const string designerFaml = "<Window @xmlns \"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n  @xmlns:x \"http://schemas.microsoft.com/winfx/2006/xaml\"\n  @xmlns:local !(this.namespace)\n  x:Class=\"App.MainWindow\" Title=\"Main\">\n  <StackPanel>\n    <TextBlock Text=\"@!Binding(Message, Mode:OneWay)!\" FontSize=\"24\" />\n    <Button Content=\"Click me\" />\n  </StackPanel>\n</Window>";
void CheckDesignerEdit(string name, Func<string, string> edit, string expectedInFaml)
{
    var conversion = FamlXamlSyntax.Convert(designerFaml);
    string newXaml = edit(conversion.Xaml);
    var mapping = conversion.MapXamlChanges(newXaml);
    if (mapping.Rejection != null) { failures++; Console.WriteLine($"FAIL designer edit {name}: rejected ({mapping.Rejection})"); return; }
    string newFaml = mapping.NewFaml ?? designerFaml;
    string roundTrip = FamlXamlSyntax.Convert(newFaml).Xaml.Replace("\r\n", "\n"); newXaml = newXaml.Replace("\r\n", "\n");
    bool ok = roundTrip == newXaml && newFaml.Contains(expectedInFaml) && newFaml.Contains("@xmlns:local !(this.namespace)");
    if (!ok) { failures++; Console.WriteLine($"FAIL designer edit {name}:\n{newFaml}"); }
    else Console.WriteLine($"ok   designer edit {name}");
}
CheckDesignerEdit("verbatim attribute", x => x.Replace("FontSize=\"24\"", "FontSize=\"32\""), "FontSize=\"32\"");
CheckDesignerEdit("binding path", x => x.Replace("{Binding Message, Mode=OneWay}", "{Binding Title, Mode=OneWay}"), "@!Binding(Title, Mode:OneWay)!");
CheckDesignerEdit("binding inside", x => x.Replace("Mode=OneWay}", "Mode=TwoWay}"), "@!Binding(Message, Mode:TwoWay)!");
CheckDesignerEdit("new element", x => x.Replace("    <Button", "    <CheckBox Content=\"New\" Margin=\"4\" />\n    <Button"), "<CheckBox Content=\"New\" Margin=\"4\" />");
CheckDesignerEdit("removed attribute", x => x.Replace(" FontSize=\"24\"", ""), "<TextBlock Text=\"@!Binding(Message, Mode:OneWay)!\" />");
CheckDesignerEdit("new binding", x => x.Replace("Content=\"Click me\"", "Content=\"{Binding Caption}\""), "Content=\"{Binding Caption}\"");
CheckDesignerEdit("unchanged", x => x, "FontSize=\"24\"");
// Line-break normalization by the designer (LF -> CRLF) is not an edit; with a real edit, only that line changes.
{
    var conversion = FamlXamlSyntax.Convert(designerFaml);
    var crlfOnly = conversion.MapXamlChanges(conversion.Xaml.Replace("\n", "\r\n"));
    bool ok = crlfOnly.Rejection == null && crlfOnly.Changes.Count == 0;
    var crlfEdit = conversion.MapXamlChanges(conversion.Xaml.Replace("\n", "\r\n").Replace("FontSize=\"24\"", "FontSize=\"40\""));
    ok &= crlfEdit.Rejection == null && crlfEdit.Changes.Count == 1 && crlfEdit.NewFaml == designerFaml.Replace("FontSize=\"24\"", "FontSize=\"40\"");
    var twoEdits = conversion.MapXamlChanges(conversion.Xaml.Replace("Title=\"Main\"", "Title=\"Main 2\"").Replace("Click me", "Press"));
    ok &= twoEdits.Rejection == null && twoEdits.Changes.Count == 2 && twoEdits.NewFaml.Contains("@xmlns:local !(this.namespace)") && twoEdits.NewFaml.Contains("Press");
    // A reformat that rewrites most of the document (every FAML-only region) is rejected; the FAML stays the source.
    // Mixed line breaks (as in the project template) with the designer's CRLF: a Binding edit stays FAML syntax.
    string mixedFaml = designerFaml.Replace("\n", "\r\n").Replace("@!Binding(Message, Mode:OneWay)!\" FontSize=\"24\" />\r\n", "@!Binding(Message, Mode:OneWay)!\" FontSize=\"24\" />\n");
    var mixed = FamlXamlSyntax.Convert(mixedFaml).MapXamlChanges(FamlXamlSyntax.Convert(mixedFaml).Xaml.Replace("\r\n", "\n").Replace("\n", "\r\n").Replace("Mode=OneWay}", "Mode=OneTime}"));
    ok &= mixed.Rejection == null && mixed.Changes.Count == 1 && mixed.NewFaml == mixedFaml.Replace("Mode:OneWay)!", "Mode:OneTime)!");
    var reformat = conversion.MapXamlChanges(conversion.Xaml.Replace("\"", "'"));
    ok &= reformat.Rejection != null && reformat.Changes.Count == 0;
    if (!ok) { failures++; Console.WriteLine($"FAIL designer line breaks / multiple edits / reformat: {crlfOnly.Changes.Count} {crlfEdit.Changes.Count} {twoEdits.Changes.Count} {reformat.Rejection}"); }
    else Console.WriteLine("ok   designer line breaks, multiple edits, reformat rejected");
}
Console.WriteLine(failures == 0 ? $"FAML XAML-syntax checks passed ({files.Count} files, {converted} converted)." : $"{failures} failure(s).");
return failures == 0 ? 0 : 1;

static string Compile(string backend, string source) => backend switch
{
    "wpf" => new WpfCompiler(FamlTestTypes.Wpf).Compile(source),
    "wpf-fsharp" => new FsharpCompiler(FamlTestTypes.Wpf).Compile(source, false),
    _ => throw new InvalidOperationException(backend)
};

sealed class FamlException(string message) : Exception(message);

// WPF metadata of the installed runtime, read once (the compiler resolves types and literals from it).
static class FamlTestTypes
{
    public static readonly ReflectionTypeSystem Wpf = new(ReflectionTypeSystem.InstalledWpfReferences());
}
