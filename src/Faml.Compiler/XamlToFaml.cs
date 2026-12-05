using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

/// <summary>
/// The XAML front end of FAML's XAML tools (the build-time XAML upgrade of x2fmigrate, and X2CC): WPF XAML as the FAML
/// the WPF backend compiles (WpfCompiler), keeping every line where it was so diagnostics point at the XAML.
/// </summary>
static class XamlToFaml
{
    const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
    const string FamlDirectives = "urn:faml";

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
    public static string? ResolveStartup(string uri, string appFolder)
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
}
