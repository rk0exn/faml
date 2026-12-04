using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using static FamlText;

/// <summary>
/// The build-time XAML upgrade (x2fmigrate --build request.txt), run by WPFExtension.FAMLFramework.targets in every build
/// of a C# WPF project that references FAML. The project's XAML files (Page, ApplicationDefinition) are converted to FAML
/// in obj\...\faml\xaml\ and compiled with the FAML compiler in this process; the build then compiles the generated code
/// instead of the XAML. A file stays ordinary XAML (BAML) whenever upgrading it could change the application:
/// <list type="bullet">
/// <item>no x:Class, or a ResourceDictionary root: such files are loaded by URI (Source, LoadComponent), which needs BAML;</item>
/// <item>its file name occurs in other markup or in a C# string literal: it may be loaded by URI (Frame.Source,
/// NavigationService, LoadComponent), which needs BAML;</item>
/// <item>the FAML compiler rejects it (markup FAML does not support yet), or it is the StartupUri of an App that stays XAML.</item>
/// </list>
/// The request has one entry per line: assembly|Name, references|file, output|directory,
/// xaml|Page or ApplicationDefinition|upgrade (true/false)|item identity|full path|path in the project, cs|full path.
/// Outputs: converted.txt (the identities of the upgraded items), generated.txt (their generated C#), report.txt.
/// Only changed work is redone: a file is converted again when its FAML differs and compiled again when its output is
/// older than the FAML, the references or this tool.
/// </summary>
static class XamlUpgrade
{
    const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
    const string FamlDirectives = "urn:faml";
    static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    // A file name ending in .xaml inside a value or a string literal ("Views/Main.xaml", "/App;component/Main.xaml").
    static readonly Regex XamlName = new(@"(?<![\w.\-])([\w.\-]+\.xaml)(?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex CSharpString = new("\"[^\"\\r\\n]*\"", RegexOptions.CultureInvariant);

    sealed class Item
    {
        public required string Kind, Identity, FullPath, ProjectPath;
        public bool Upgrade;
        public XDocument? Document;
        public string Text = "";
        public string? Class, Reason;
        public Item? StartupTarget;   // App only: the StartupUri target the upgraded App creates (faml:Startup)
        public string FamlFile = "", GeneratedFile = "";
        public bool StartupOfXamlApp;   // stays XAML as the StartupUri of an App that stays XAML (reported on the console)
        public bool Eligible => Reason == null;
    }

    public static int Run(string requestPath)
    {
        string assembly = "", references = "", output = "", generatedRoot = "\0";
        var items = new List<Item>();
        var sources = new List<string>();
        foreach (string line in File.ReadAllLines(requestPath))
        {
            string[] f = line.Split('|');
            switch (f[0])
            {
                case "assembly" when f.Length == 2: assembly = f[1]; break;
                case "references" when f.Length == 2: references = f[1]; break;
                case "output" when f.Length == 2: output = Path.GetFullPath(f[1]); break;
                case "xaml" when f.Length == 6:
                    items.Add(new Item { Kind = f[1], Upgrade = !f[2].Equals("false", StringComparison.OrdinalIgnoreCase), Identity = f[3], FullPath = Path.GetFullPath(f[4]), ProjectPath = f[5].Replace('/', '\\') });
                    break;
                case "cs" when f.Length == 2: sources.Add(f[1]); break;
                case "language" when f.Length == 2: FamlText.Set(f[1]); break;
                case "generated" when f.Length == 2: generatedRoot = Portable.TrimEndingSeparator(Path.GetFullPath(f[1])) + Path.DirectorySeparatorChar; break;
                case "": break;
                default: throw new MigrationException(L("要求ファイルの行が無効です: ", "Invalid request line: ") + line);
            }
        }
        if (assembly.Length == 0 || output.Length == 0) throw new MigrationException(L("要求ファイルにアセンブリ名または出力ディレクトリがありません。", "The request names no assembly or output directory."));
        Directory.CreateDirectory(output);

        // 1. What each file is.
        var seen = new HashSet<string>(PathComparer);
        foreach (var item in items)
        {
            if (!seen.Add(item.FullPath)) { item.Reason = L("複数回含まれています", "included more than once"); continue; }
            try { item.Text = File.ReadAllText(item.FullPath); item.Document = Parse(item.Text); }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { item.Reason = L("XML として読み込めません (WPF のマークアップ コンパイラが報告します): ", "not readable as XML (the WPF markup compiler reports it): ") + ex.Message; continue; }
            var root = item.Document.Root!;
            item.Class = (string?)root.Attribute(XName.Get("Class", X));
            if (!item.Upgrade) item.Reason = "FamlUpgrade=false";
            else if (item.ProjectPath.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(item.ProjectPath)) item.Reason = L("プロジェクト ディレクトリの外にあります", "outside the project directory");
            else if (item.Class == null) item.Reason = L("x:Class がありません (URI で BAML として読み込まれます)", "no x:Class (loaded by URI, as BAML)");
            else if (root.Name == XName.Get("ResourceDictionary", P)) item.Reason = L("ルートが ResourceDictionary です (URI で BAML として読み込まれます)", "ResourceDictionary root (loaded by URI, as BAML)");
            else
            {
                string relative = item.ProjectPath[..^Path.GetExtension(item.ProjectPath).Length];
                item.FamlFile = Path.Combine(output, relative + ".faml");
                item.GeneratedFile = Path.Combine(output, relative + ".g.cs");
            }
        }

        // 2. The StartupUri of an upgraded App becomes faml:Startup (the class is created directly; it may be FAML or XAML).
        var app = items.FirstOrDefault(i => i.Kind == "ApplicationDefinition" && i.Eligible);
        XAttribute? startupUri = app?.Document!.Root!.Attribute("StartupUri");
        if (app != null && startupUri != null)
        {
            string? target = ResolveStartup(startupUri.Value, Path.GetDirectoryName(app.ProjectPath) ?? "");
            app.StartupTarget = target == null ? null : items.FirstOrDefault(i => i.Document != null && i.Class != null && PathComparer.Equals(i.ProjectPath, target));
            if (app.StartupTarget == null) app.Reason = L($"StartupUri '{startupUri.Value}' がこのプロジェクトの x:Class を持つ XAML ファイルではありません", $"its StartupUri '{startupUri.Value}' is not an x:Class XAML file of this project");
        }

        // 3. Files referred to by name (markup values, C# string literals) may be loaded by URI: they keep their BAML.
        var referenced = new Dictionary<string, string>(PathComparer);   // file name -> where
        foreach (var item in items.Where(i => i.Document != null))
            foreach (var value in Values(item.Document!.Root!))
            {
                if (value is XAttribute a && a == startupUri && app is { Eligible: true }) continue;
                string text = value is XAttribute attribute ? attribute.Value : ((XText)value).Value;
                foreach (Match m in XamlName.Matches(text))
                    if (!PathComparer.Equals(m.Groups[1].Value, Path.GetFileName(item.FullPath))) referenced.TryAdd(m.Groups[1].Value, item.ProjectPath);
            }
        foreach (string source in sources.Where(s => !Path.GetFullPath(s).StartsWith(generatedRoot, StringComparison.OrdinalIgnoreCase)))
        {
            string text;
            try { text = File.ReadAllText(source); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (text.IndexOf(".xaml", StringComparison.OrdinalIgnoreCase) < 0) continue;
            foreach (Match literal in CSharpString.Matches(text))
                foreach (Match m in XamlName.Matches(literal.Value)) referenced.TryAdd(m.Groups[1].Value, Path.GetFileName(source));
        }
        foreach (var item in items.Where(i => i.Eligible))
            if (referenced.TryGetValue(Path.GetFileName(item.FullPath), out string? where)) item.Reason = L($"{where} でファイル名が参照されています (URI で BAML として読み込まれる可能性があります)", $"referred to by name in {where} (it may be loaded by URI, as BAML)");
        KeepStartupOfXamlApp(app);

        // 4. Convert and compile.
        var tool = File.GetLastWriteTimeUtc(typeof(XamlUpgrade).Assembly.Location);
        List<string> referencePaths = File.Exists(references)
            ? File.ReadAllLines(references).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : [];
        DateTime newestInput = referencePaths.Where(File.Exists).Select(File.GetLastWriteTimeUtc).Append(tool)
            .Append(File.Exists(references) ? File.GetLastWriteTimeUtc(references) : DateTime.MinValue).Max();
        ReflectionTypeSystem? types = null;
        var failures = new List<string>();
        try
        {
            foreach (var item in items.Where(i => i.Eligible))
            {
                string faml = ToFaml(item.Text, item.Document!, item.Kind, item.StartupTarget?.Class);
                Directory.CreateDirectory(Path.GetDirectoryName(item.FamlFile)!);
                if (!File.Exists(item.FamlFile) || File.ReadAllText(item.FamlFile) != faml) File.WriteAllText(item.FamlFile, faml, new UTF8Encoding(false));
                if (File.Exists(item.GeneratedFile) && File.GetLastWriteTimeUtc(item.GeneratedFile) >= File.GetLastWriteTimeUtc(item.FamlFile)
                    && File.GetLastWriteTimeUtc(item.GeneratedFile) >= newestInput) continue;
                try
                {
                    types ??= new ReflectionTypeSystem(referencePaths.Count > 0 ? referencePaths : ReflectionTypeSystem.InstalledWpfReferences());
                    string folder = Path.GetDirectoryName(item.ProjectPath) ?? "";
                    string baseUri = "pack://application:,,,/" + assembly + ";component/" + string.Concat(folder.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(s => s + "/"));
                    string generated = new WpfCompiler(types, baseUri).Compile(faml);
                    if (!File.Exists(item.GeneratedFile) || File.ReadAllText(item.GeneratedFile) != generated) File.WriteAllText(item.GeneratedFile, generated, new UTF8Encoding(false));
                    else File.SetLastWriteTimeUtc(item.GeneratedFile, DateTime.UtcNow);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (File.Exists(item.GeneratedFile)) File.Delete(item.GeneratedFile);
                    item.Reason = L("FAML はこのマークアップにまだ対応していません: ", "FAML does not support this markup yet: ") + (ex is FamlException or XmlException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}");
                    failures.Add(item.ProjectPath);
                }
            }
        }
        finally { types?.Dispose(); }
        KeepStartupOfXamlApp(app);

        // 5. Results, and removal of outputs of files that are no longer upgraded.
        var upgraded = items.Where(i => i.Eligible).ToList();
        var keep = new HashSet<string>(upgraded.SelectMany(i => new[] { i.FamlFile, i.GeneratedFile }), PathComparer);
        foreach (string file in Directory.EnumerateFiles(output, "*.*", SearchOption.AllDirectories))
            if ((file.EndsWith(".faml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)) && !keep.Contains(file))
                File.Delete(file);
        WriteIfChanged(Path.Combine(output, "converted.txt"), upgraded.Select(i => i.Identity));
        WriteIfChanged(Path.Combine(output, "generated.txt"), upgraded.Select(i => i.GeneratedFile));
        WriteIfChanged(Path.Combine(output, "report.txt"), items.Select(i => i.Eligible ? "FAML  " + i.ProjectPath : "XAML  " + i.ProjectPath + "  (" + i.Reason + ")"));
        Console.WriteLine(L($"FAML: {items.Count} 個中 {upgraded.Count} 個の XAML ファイルを FAML にアップグレードしました (詳細: {Path.Combine(output, "report.txt")})。",
            $"FAML: {upgraded.Count} of {items.Count} XAML file(s) upgraded to FAML (details: {Path.Combine(output, "report.txt")})."));
        foreach (var item in items.Where(i => failures.Contains(i.ProjectPath) || i.StartupOfXamlApp))
            Console.WriteLine(L($"FAML: {item.ProjectPath} は XAML のままです: {item.Reason}", $"FAML: {item.ProjectPath} stays XAML: {item.Reason}"));
        return 0;
    }

    // An App that stays XAML (for whatever reason) loads its StartupUri as BAML: the target stays XAML too. (The App's
    // StartupUri is not counted as a reference while the App is upgradable, because the upgrade replaces it.)
    static void KeepStartupOfXamlApp(Item? app)
    {
        if (app is { Eligible: false, StartupTarget: { Eligible: true } startup })
        {
            startup.Reason = L($"XAML のままの {app.ProjectPath} の StartupUri です", $"the StartupUri of {app.ProjectPath}, which stays XAML");
            startup.StartupOfXamlApp = true;
        }
    }

    /// <summary>Parses XAML with line information (no DTDs, no external resolution).</summary>
    public static XDocument Parse(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
    }

    /// <summary>
    /// The FAML of a XAML document, as a text transformation that keeps every line where it was (diagnostics of the
    /// FAML compiler point at the XAML file's lines). FAML reads @@ as one literal @, so the @ of literal attribute
    /// values (not markup extensions) and of text are doubled; line breaks and tabs in literal attribute values become
    /// spaces, as XML attribute normalization makes them in XAML (FAML would keep them), and the line breaks move behind
    /// the value. For the build-time upgrade (doc and kind given), the root also gets: x:ClassModifier="public" when it
    /// has none (XAML's default: the generated class is public), faml:Main="False" for an Application compiled as a Page
    /// (XAML generates Main only for the ApplicationDefinition), and faml:Startup instead of the App's StartupUri.
    /// </summary>
    public static string ToFaml(string xaml, XDocument? doc = null, string? kind = null, string? startupClass = null)
    {
        string extras = "";
        if (doc?.Root is { } root && kind != null)
        {
            var added = new StringBuilder();
            string? x = root.GetPrefixOfNamespace(X);
            if (root.Attribute(XName.Get("ClassModifier", X)) == null && x != null) added.Append($" {x}:ClassModifier=\"public\"");
            bool application = root.Name == XName.Get("Application", P);
            bool main = application && kind == "Page" && root.Attribute(XName.Get("Main", FamlDirectives)) == null;
            bool startup = application && kind == "ApplicationDefinition" && startupClass != null;
            if (main || startup)
            {
                string? f = root.GetPrefixOfNamespace(FamlDirectives);
                if (f == null) { f = "faml"; while (root.GetNamespaceOfPrefix(f) != null) f += "_"; added.Append($" xmlns:{f}=\"{FamlDirectives}\""); }
                if (main) added.Append($" {f}:Main=\"False\"");
                if (startup) added.Append($" {f}:Startup=\"{startupClass}\"");
            }
            extras = added.ToString();
        }
        var result = new StringBuilder(xaml.Length + extras.Length + 16);
        bool rootSeen = false;
        int i = 0;
        while (i < xaml.Length)
        {
            if (xaml[i] != '<')
            {
                int next = xaml.IndexOf('<', i);
                if (next < 0) next = xaml.Length;
                result.Append(EscapeAt(xaml[i..next]));
                i = next;
            }
            else if (At(xaml, i, "<!--")) i = CopyThrough(xaml, i, "-->", result);
            else if (At(xaml, i, "<![CDATA["))
            {
                int end = xaml.IndexOf("]]>", i, StringComparison.Ordinal);
                if (end < 0) end = xaml.Length - 3;
                result.Append("<![CDATA[").Append(xaml[(i + 9)..end].Replace("@", "@@", StringComparison.Ordinal)).Append("]]>");
                i = end + 3;
            }
            else if (At(xaml, i, "<?")) i = CopyThrough(xaml, i, "?>", result);
            else if (At(xaml, i, "<!") || At(xaml, i, "</")) i = CopyThrough(xaml, i, ">", result);
            else
            {
                bool isRoot = !rootSeen;
                rootSeen = true;
                i = StartTag(xaml, i, result, isRoot ? extras : "", isRoot && startupClass != null);
            }
        }
        return result.ToString();
    }

    static bool At(string text, int i, string what) => string.CompareOrdinal(text, i, what, 0, what.Length) == 0;

    static int CopyThrough(string text, int i, string end, StringBuilder result)
    {
        int stop = text.IndexOf(end, i, StringComparison.Ordinal);
        stop = stop < 0 ? text.Length : stop + end.Length;
        result.Append(text, i, stop - i);
        return stop;
    }

    // A start tag: literal attribute values escaped; the root's extra attributes before its end; StartupUri blanked
    // (its characters become spaces, its line breaks stay).
    static int StartTag(string text, int i, StringBuilder result, string extras, bool dropStartupUri)
    {
        int n = text.Length;
        result.Append('<'); i++;
        while (i < n && !char.IsWhiteSpace(text[i]) && text[i] is not ('>' or '/')) result.Append(text[i++]);
        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(text[i])) result.Append(text[i++]);
            if (i >= n) break;
            if (text[i] == '>' || At(text, i, "/>")) { result.Append(extras); return CopyThrough(text, i, ">", result); }
            int nameStart = i;
            while (i < n && !char.IsWhiteSpace(text[i]) && text[i] is not ('=' or '>' or '/')) i++;
            string name = text[nameStart..i];
            int equals = text.IndexOf('=', i);
            int open = equals < 0 ? -1 : text.IndexOfAny(['"', '\''], equals);
            int close = open < 0 ? -1 : text.IndexOf(text[open], open + 1);
            if (close < 0) { result.Append(text, nameStart, n - nameStart); return n; }   // not well-formed: the compiler reports it
            string raw = text[(open + 1)..close];
            if (dropStartupUri && name == "StartupUri")
                foreach (char c in text.AsSpan(nameStart, close + 1 - nameStart)) result.Append(c is '\r' or '\n' ? c : ' ');
            else if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal) || IsMarkupExtension(raw))
                result.Append(text, nameStart, close + 1 - nameStart);
            else
            {
                result.Append(text, nameStart, open + 1 - nameStart);
                int breaks = 0;
                for (int k = 0; k < raw.Length; k++)
                {
                    char c = raw[k];
                    if (c is '\r' or '\n') { if (c == '\r' && k + 1 < raw.Length && raw[k + 1] == '\n') k++; result.Append(' '); breaks++; }
                    else if (c == '\t') result.Append(' ');
                    else if (c == '@') result.Append("@@");
                    else if (c == '&' && EncodedAt(raw, k) is int length and > 0) { result.Append("@@"); k += length - 1; }
                    else result.Append(c);
                }
                result.Append(text[open]).Append('\n', breaks);
            }
            i = close + 1;
        }
        return i;
    }

    // A markup extension: {...}, but not the {} escape of a literal (as FamlSyntax.IsExpression).
    static bool IsMarkupExtension(string raw)
    {
        string v = raw.TrimStart();
        return v.StartsWith('{') && !v.StartsWith("{}", StringComparison.Ordinal);
    }

    // Text content: @ (also written as a character reference) becomes @@.
    static string EscapeAt(string text)
    {
        if (text.IndexOf('@') < 0 && text.IndexOf("&#", StringComparison.Ordinal) < 0) return text;
        var r = new StringBuilder(text.Length + 8);
        for (int k = 0; k < text.Length; k++)
        {
            if (text[k] == '@') r.Append("@@");
            else if (text[k] == '&' && EncodedAt(text, k) is int length and > 0) { r.Append("@@"); k += length - 1; }
            else r.Append(text[k]);
        }
        return r.ToString();
    }

    // The length of a character reference to @ (&#64; or &#x40;) at k, else 0.
    static int EncodedAt(string text, int k)
    {
        var m = Regex.Match(text[k..], @"^&#(?:0*64|[xX]0*40);");
        return m.Success ? m.Length : 0;
    }

    // StartupUri, as WPF resolves it for the App: relative to the App's folder, "/x" from the project root, and the
    // pack and ";component/" forms of this application. Null for other locations.
    static string? ResolveStartup(string uri, string appFolder)
    {
        string u = uri.Trim().Replace('\\', '/');
        const string pack = "pack://application:,,,";
        if (u.StartsWith(pack, StringComparison.OrdinalIgnoreCase)) u = u[pack.Length..];
        else if (u.Contains("://", StringComparison.Ordinal)) return null;
        int component = u.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
        if (component >= 0) u = "/" + u[(component + ";component/".Length)..];
        var parts = new List<string>(u.StartsWith('/') ? [] : appFolder.Split('\\', StringSplitOptions.RemoveEmptyEntries));
        foreach (string part in u.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(Uri.UnescapeDataString(part));
        }
        return parts.Count == 0 ? null : string.Join("\\", parts);
    }

    // Every attribute value and text node of the document (the places a URI can be written in markup).
    static IEnumerable<XObject> Values(XElement root)
    {
        foreach (var e in root.DescendantsAndSelf())
        {
            foreach (var a in e.Attributes()) if (!a.IsNamespaceDeclaration) yield return a;
            foreach (var t in e.Nodes().OfType<XText>()) yield return t;
        }
    }

    static void WriteIfChanged(string path, IEnumerable<string> lines)
    {
        string text = string.Concat(lines.Select(l => l + Environment.NewLine));
        if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}

sealed class FamlException(string message) : Exception(message);
