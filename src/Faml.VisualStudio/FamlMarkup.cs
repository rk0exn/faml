using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Faml.VisualStudio
{
    /// <summary>Where a position of FAML text lies.</summary>
    internal enum FamlMarkupKind
    {
        /// <summary>Element content (between tags).</summary>
        Content,
        /// <summary>The element name of a start tag (<c>&lt;Gr|</c>), including right after <c>&lt;</c>.</summary>
        ElementName,
        /// <summary>An attribute name in a start tag (after whitespace).</summary>
        AttributeName,
        /// <summary>Inside a quoted attribute value.</summary>
        AttributeValue,
        /// <summary>Elsewhere inside a start tag (after <c>=</c>, inside <c>@xmlns</c>, ...).</summary>
        InsideTag,
        /// <summary>The name of an end tag (<c>&lt;/Gr|</c>), including right after <c>&lt;/</c>.</summary>
        EndTagName,
        /// <summary>A comment.</summary>
        Comment,
        /// <summary>CDATA, processing instruction, DOCTYPE, or after an end tag's name.</summary>
        Other,
    }

    /// <summary>An element whose start tag is complete and which is not closed yet.</summary>
    internal sealed class FamlOpenElement
    {
        public FamlOpenElement(string name, int start) { Name = name; Start = start; }
        public string Name { get; }
        /// <summary>Offset of the start tag's <c>&lt;</c>.</summary>
        public int Start { get; }
    }

    internal sealed class FamlMarkupContext
    {
        public FamlMarkupKind Kind { get; set; }
        /// <summary>The open elements at the position, outermost first.</summary>
        public IReadOnlyList<FamlOpenElement> Open { get; set; }
        /// <summary>The start tag's element name (start tag kinds), or the end tag's typed name (<see cref="FamlMarkupKind.EndTagName"/>).</summary>
        public string TagName { get; set; } = "";
        /// <summary>Offset of the current tag's <c>&lt;</c> (-1 outside tags).</summary>
        public int TagStart { get; set; } = -1;
        /// <summary>Offset just after the start tag's element name.</summary>
        public int NameEnd { get; set; } = -1;
        public FamlOpenElement Parent => Open.Count > 0 ? Open[Open.Count - 1] : null;
    }

    /// <summary>
    /// A tolerant scanner of FAML (and XAML) markup for the editor: it reads incomplete documents as they are being
    /// typed and tells where a position lies (element name, attribute name or value, end tag, content, comment) and
    /// which elements are open there. FAML-only syntax (<c>@xmlns "uri"</c>, <c>@!Binding(...)!</c> in quotes) needs no
    /// special handling: it never contains an unquoted <c>&lt;</c> or <c>&gt;</c>.
    /// </summary>
    internal static class FamlMarkup
    {
        public static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == ':' || c == '-';

        public static FamlMarkupContext Analyze(string text, int position)
        {
            position = Math.Max(0, Math.Min(position, text.Length));
            var open = new List<FamlOpenElement>();
            FamlMarkupContext Result(FamlMarkupKind kind) => new FamlMarkupContext { Kind = kind, Open = open };
            int i = 0;
            while (i < position)
            {
                if (text[i] != '<') { i++; continue; }
                string end = At(text, i, "<!--") ? "-->" : At(text, i, "<![CDATA[") ? "]]>" : At(text, i, "<?") ? "?>" : At(text, i, "<!") ? ">" : null;
                if (end != null)
                {
                    int stop = text.IndexOf(end, i + 2, StringComparison.Ordinal);
                    if (stop < 0 || position < stop + end.Length) return Result(end == "-->" ? FamlMarkupKind.Comment : FamlMarkupKind.Other);
                    i = stop + end.Length;
                    continue;
                }
                if (At(text, i, "</"))
                {
                    int nameStart = i + 2, nameEnd = nameStart;
                    while (nameEnd < text.Length && IsNameChar(text[nameEnd])) nameEnd++;
                    int close = text.IndexOf('>', nameEnd);
                    int next = text.IndexOf('<', nameEnd);
                    if (next >= 0 && (close < 0 || next < close)) close = -1;   // "</Gr" followed by another tag: unterminated
                    if (close < 0 || position <= close)
                    {
                        if (position <= nameEnd)
                            return new FamlMarkupContext { Kind = FamlMarkupKind.EndTagName, Open = open, TagName = text.Substring(nameStart, position - nameStart), TagStart = i, NameEnd = nameEnd };
                        if (close >= 0 || position <= (next < 0 ? text.Length : next)) return Result(FamlMarkupKind.Other);
                    }
                    string name = text.Substring(nameStart, nameEnd - nameStart);
                    for (int k = open.Count - 1; k >= 0; k--)
                        if (open[k].Name == name) { open.RemoveRange(k, open.Count - k); break; }
                    i = close >= 0 ? close + 1 : nameEnd;
                    continue;
                }
                // Start tag.
                int tagNameStart = i + 1, tagNameEnd = tagNameStart;
                while (tagNameEnd < text.Length && IsNameChar(text[tagNameEnd])) tagNameEnd++;
                string tagName = text.Substring(tagNameStart, tagNameEnd - tagNameStart);
                if (position <= tagNameEnd)
                    return new FamlMarkupContext { Kind = FamlMarkupKind.ElementName, Open = open, TagName = text.Substring(tagNameStart, position - tagNameStart), TagStart = i, NameEnd = tagNameEnd };
                int tagEnd = -1, k2 = tagNameEnd;
                char quote = '\0';
                for (; k2 < text.Length; k2++)
                {
                    char c = text[k2];
                    if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                    if (c == '"' || c == '\'') quote = c;
                    else if (c == '>') { tagEnd = k2; break; }
                    else if (c == '<') break;   // the tag is unterminated: another tag begins
                }
                int limit = tagEnd >= 0 ? tagEnd : k2;
                if (position <= limit)
                    return InsideStartTag(text, position, open, tagName, i, tagNameEnd);
                if (tagEnd >= 0 && text[tagEnd - 1] != '/' && tagName.Length > 0) open.Add(new FamlOpenElement(tagName, i));
                i = tagEnd >= 0 ? tagEnd + 1 : k2;
            }
            return Result(FamlMarkupKind.Content);
        }

        private static FamlMarkupContext InsideStartTag(string text, int position, List<FamlOpenElement> open, string tagName, int tagStart, int nameEnd)
        {
            var context = new FamlMarkupContext { Open = open, TagName = tagName, TagStart = tagStart, NameEnd = nameEnd };
            char quote = '\0';
            for (int k = nameEnd; k < position; k++)
            {
                char c = text[k];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c == '"' || c == '\'') quote = c;
            }
            if (quote != '\0') { context.Kind = FamlMarkupKind.AttributeValue; return context; }
            int word = position;
            while (word > nameEnd && IsNameChar(text[word - 1])) word--;
            context.Kind = word > nameEnd && char.IsWhiteSpace(text[word - 1]) || word == position && char.IsWhiteSpace(text[position - 1])
                ? FamlMarkupKind.AttributeName : FamlMarkupKind.InsideTag;
            return context;
        }

        /// <summary>
        /// The end tag to insert after a <c>&gt;</c> typed at <paramref name="gt"/>: the element name when the
        /// <c>&gt;</c> ends a start tag (not <c>/&gt;</c>) that is not already followed by its end tag; otherwise null.
        /// </summary>
        public static string ClosingTagFor(string text, int gt)
        {
            if (gt <= 0 || gt >= text.Length || text[gt] != '>' || text[gt - 1] == '/') return null;
            var context = Analyze(text, gt);
            if (context.Kind != FamlMarkupKind.ElementName && context.Kind != FamlMarkupKind.AttributeName && context.Kind != FamlMarkupKind.InsideTag) return null;
            string name = context.Kind == FamlMarkupKind.ElementName ? text.Substring(context.TagStart + 1, context.NameEnd - context.TagStart - 1) : context.TagName;
            if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_')) return null;
            if (string.CompareOrdinal(text, gt + 1, "</" + name, 0, name.Length + 2) == 0) return null;
            return name;
        }

        /// <summary>
        /// Enter between <c>&lt;X ...&gt;</c> and <c>&lt;/X&gt;</c>: the start tag's offset, so the caller can put the end
        /// tag on its own line and the caret on an indented line between them; otherwise -1.
        /// </summary>
        public static int ExpandableTagAt(string text, int caret)
        {
            if (caret <= 1 || caret > text.Length || text[caret - 1] != '>' || text[caret - 2] == '/') return -1;
            var context = Analyze(text, caret - 1);
            if (context.Kind != FamlMarkupKind.ElementName && context.Kind != FamlMarkupKind.AttributeName && context.Kind != FamlMarkupKind.InsideTag) return -1;
            string name = text.Substring(context.TagStart + 1, context.NameEnd - context.TagStart - 1);
            string endTag = "</" + name + ">";
            return name.Length > 0 && string.CompareOrdinal(text, caret, endTag, 0, endTag.Length) == 0 ? context.TagStart : -1;
        }

        /// <summary>
        /// The indentation (in columns) of the line starting at <paramref name="lineStart"/>: one level inside the
        /// innermost open element, the start tag's level for an end tag, aligned with the first attribute inside a
        /// start tag that continues on this line. Null where the editor should keep its default (comments, values).
        /// </summary>
        public static int? DesiredIndentation(string text, int lineStart, int indentSize, int tabSize)
        {
            var context = Analyze(text, lineStart);
            switch (context.Kind)
            {
                case FamlMarkupKind.AttributeName:
                case FamlMarkupKind.InsideTag:
                case FamlMarkupKind.ElementName:
                {
                    // Continuation of a start tag: under its first attribute, or one level in.
                    int first = context.NameEnd;
                    while (first < text.Length && (text[first] == ' ' || text[first] == '\t')) first++;
                    bool sameLine = first < lineStart && first < text.Length && text[first] != '\r' && text[first] != '\n';
                    return sameLine ? Column(text, first, tabSize) : LineIndentation(text, context.TagStart, tabSize) + indentSize;
                }
                case FamlMarkupKind.Content:
                {
                    int k = lineStart;
                    while (k < text.Length && (text[k] == ' ' || text[k] == '\t')) k++;
                    if (At(text, k, "</"))
                    {
                        int nameEnd = k + 2;
                        while (nameEnd < text.Length && IsNameChar(text[nameEnd])) nameEnd++;
                        string name = text.Substring(k + 2, nameEnd - k - 2);
                        for (int e = context.Open.Count - 1; e >= 0; e--)
                            if (context.Open[e].Name == name || name.Length == 0) return LineIndentation(text, context.Open[e].Start, tabSize);
                        return context.Parent != null ? LineIndentation(text, context.Parent.Start, tabSize) : 0;
                    }
                    return context.Parent != null ? LineIndentation(text, context.Parent.Start, tabSize) + indentSize : 0;
                }
                default:
                    return null;
            }
        }

        /// <summary>Leading whitespace of the line containing <paramref name="offset"/>, in columns.</summary>
        public static int LineIndentation(string text, int offset, int tabSize)
        {
            int start = LineStart(text, offset), columns = 0;
            for (int k = start; k < text.Length && (text[k] == ' ' || text[k] == '\t'); k++)
                columns = text[k] == '\t' ? (columns / tabSize + 1) * tabSize : columns + 1;
            return columns;
        }

        /// <summary>The column of <paramref name="offset"/> in its line (tabs expanded).</summary>
        public static int Column(string text, int offset, int tabSize)
        {
            int columns = 0;
            for (int k = LineStart(text, offset); k < offset; k++)
                columns = text[k] == '\t' ? (columns / tabSize + 1) * tabSize : columns + 1;
            return columns;
        }

        public static int LineStart(string text, int offset)
        {
            int k = Math.Min(offset, text.Length);
            while (k > 0 && text[k - 1] != '\n' && text[k - 1] != '\r') k--;
            return k;
        }

        /// <summary>Whitespace for an indentation of <paramref name="columns"/> columns.</summary>
        public static string Whitespace(int columns, int tabSize, bool useTabs) =>
            useTabs && tabSize > 0 ? new string('\t', columns / tabSize) + new string(' ', columns % tabSize) : new string(' ', Math.Max(0, columns));

        private static readonly Regex NamespaceDeclaration = new Regex(@"\bxmlns(?::(?<prefix>[A-Za-z_][\w.-]*))?\s*=\s*(?:""(?<uri>[^""]*)""|'(?<uri>[^']*)')", RegexOptions.CultureInvariant);

        /// <summary>The XML namespace prefixes declared in XAML text ("" for the default namespace), first declaration wins.</summary>
        public static Dictionary<string, string> Namespaces(string xaml)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in NamespaceDeclaration.Matches(xaml))
            {
                string prefix = m.Groups["prefix"].Success ? m.Groups["prefix"].Value : "";
                if (!result.ContainsKey(prefix)) result[prefix] = System.Net.WebUtility.HtmlDecode(m.Groups["uri"].Value);
            }
            return result;
        }

        private static bool At(string text, int index, string token) => index >= 0 && string.CompareOrdinal(text, index, token, 0, token.Length) == 0;
    }
}
