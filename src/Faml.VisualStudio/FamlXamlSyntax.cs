using System;
using System.Collections.Generic;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using static FamlText;

namespace Faml.VisualStudio
{
    /// <summary>
    /// Rewrites FAML-only syntax into the XAML-compatible syntax that the FAML compiler also accepts:
    /// <list type="bullet">
    /// <item><c>@xmlns "uri"</c> / <c>@xmlns:p uri</c> become <c>xmlns="uri"</c> / <c>xmlns:p="uri"</c>.</item>
    /// <item><c>@xmlns:p !(this.namespace)</c> becomes <c>xmlns:p="clr-namespace:&lt;x:Class namespace&gt;"</c>.</item>
    /// <item><c>@xmlns:p !Some.Namespace</c> becomes <c>xmlns:p="clr-namespace:Some.Namespace"</c>.</item>
    /// <item>An attribute value <c>@!Binding(Path, Mode:OneWay)!</c> becomes <c>{Binding Path, Mode=OneWay}</c>.</item>
    /// <item>A line break written inside a literal attribute value (kept by FAML, a space in XML) becomes <c>&amp;#10;</c>.</item>
    /// <item><c>@@</c> in a literal attribute value becomes <c>@</c>, as the compiler reads it (an <c>@</c> written as
    /// <c>&amp;#64;</c> counts too), so XAML tools show the text the application shows.</item>
    /// </list>
    /// Comments, CDATA and processing instructions are copied verbatim.
    /// The editor keeps FAML; the preview receives this XAML, and <see cref="FamlXamlConversion"/> maps positions
    /// between the two texts (for diagnostics and IntelliSense).
    /// </summary>
    public static class FamlXamlSyntax
    {
        private static readonly Regex NamespaceName = new Regex(@"^xmlns(?::[A-Za-z_][\w.-]*)?$", RegexOptions.CultureInvariant);
        private static readonly Regex ClassAttribute = new Regex(@"(?:^|\s)[A-Za-z_][\w.-]*:Class\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", RegexOptions.CultureInvariant);
        // The arguments may contain parentheses (Path=(Grid.Row), (Validation.Errors)[0]) and span lines.
        private static readonly Regex FamlBinding = new Regex(@"^@!Binding\((?<args>.*)\)!$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        private static readonly Regex OptionName = new Regex(@"^\s*(?<key>[A-Za-z_][A-Za-z0-9_.]*)\s*:(?<value>.*)$", RegexOptions.CultureInvariant);

        public static bool ContainsFamlOnlySyntax(string input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            return Convert(input).Edits.Count > 0;
        }

        public static string ToXamlCompatible(string input) => Convert(input).Xaml;

        /// <summary>Converts FAML to XAML and records every rewritten region.</summary>
        /// <exception cref="FamlSyntaxException">The FAML-only syntax is malformed.</exception>
        public static FamlXamlConversion Convert(string input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            string classNamespace = null;
            var result = new StringBuilder(input.Length + 64);
            var edits = new List<FamlXamlEdit>();
            bool inTag = false;
            int i = 0;
            while (i < input.Length)
            {
                if (!inTag)
                {
                    string end = StartsWith(input, i, "<!--") ? "-->" : StartsWith(input, i, "<![CDATA[") ? "]]>" : StartsWith(input, i, "<?") ? "?>" : null;
                    if (end != null)
                    {
                        int stop = input.IndexOf(end, i, StringComparison.Ordinal);
                        if (stop < 0) throw new FamlSyntaxException(L("XML コメント、CDATA セクションまたは処理命令が閉じていません。", "Unterminated XML comment, CDATA section or processing instruction."), i, input.Length - i);
                        stop += end.Length;
                        result.Append(input, i, stop - i);
                        i = stop;
                        continue;
                    }
                }
                char c = input[i];
                if (!inTag)
                {
                    if (c == '<') inTag = true;
                    result.Append(c); i++;
                    continue;
                }
                if (c == '>') { inTag = false; result.Append(c); i++; continue; }
                if (c == '"' || c == '\'')
                {
                    int close = input.IndexOf(c, i + 1);
                    if (close < 0) throw new FamlSyntaxException(L("属性値が閉じていません。", "Unterminated attribute value."), i, input.Length - i);
                    string value = input.Substring(i + 1, close - i - 1);
                    string converted = ConvertAttributeValue(value) ?? ConvertLiteral(value);
                    if (converted == null) result.Append(input, i, close - i + 1);
                    else
                    {
                        // value is still in its escaped source form
                        edits.Add(new FamlXamlEdit(i + 1, value.Length, result.Length + 1, converted.Length));
                        result.Append(c).Append(converted).Append(c);
                    }
                    i = close + 1;
                    continue;
                }
                if (c == '@' && (i == 0 || char.IsWhiteSpace(input[i - 1])) && StartsWith(input, i, "@xmlns"))
                {
                    int directiveStart = i;
                    int start = ++i;
                    while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] != '=' && input[i] != '>' && input[i] != '/') i++;
                    string name = input.Substring(start, i - start);
                    if (!NamespaceName.IsMatch(name)) throw new FamlSyntaxException(L($"名前空間ディレクティブ @{name} が無効です。", $"Invalid namespace directive @{name}."), directiveStart, i - directiveStart);
                    while (i < input.Length && char.IsWhiteSpace(input[i])) i++;
                    if (i >= input.Length) throw new FamlSyntaxException(L("名前空間ディレクティブの値がありません。", "Missing namespace directive value."), directiveStart, i - directiveStart);
                    string value;
                    if (input[i] == '"' || input[i] == '\'')
                    {
                        char q = input[i];
                        int close = input.IndexOf(q, i + 1);
                        if (close < 0) throw new FamlSyntaxException(L("名前空間ディレクティブの値が閉じていません。", "Unterminated namespace directive value."), directiveStart, input.Length - directiveStart);
                        value = input.Substring(i + 1, close - i - 1);
                        i = close + 1;
                    }
                    else
                    {
                        int valueStart = i;
                        while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] != '>' && !(input[i] == '/' && i + 1 < input.Length && input[i + 1] == '>')) i++;
                        value = input.Substring(valueStart, i - valueStart);
                        if (value.Length == 0) throw new FamlSyntaxException(L("名前空間ディレクティブの値がありません。", "Missing namespace directive value."), directiveStart, i - directiveStart);
                    }
                    if (value == "!(this.namespace)")
                    {
                        if (classNamespace == null) classNamespace = FindClassNamespace(input, directiveStart, i - directiveStart);
                        value = "clr-namespace:" + classNamespace;
                    }
                    else if (value.StartsWith("!", StringComparison.Ordinal)) value = "clr-namespace:" + value.Substring(1);
                    string replacement = name + "=\"" + SecurityElement.Escape(value) + "\"";
                    edits.Add(new FamlXamlEdit(directiveStart, i - directiveStart, result.Length, replacement.Length));
                    result.Append(replacement);
                    continue;
                }
                result.Append(c); i++;
            }
            return new FamlXamlConversion(input, result.ToString(), edits);
        }

        private static readonly Regex XamlBinding = new Regex(@"^\{Binding(?:\s+(?<args>[^{}""']*))?\}$", RegexOptions.CultureInvariant);
        private static readonly Regex XamlOption = new Regex(@"^\s*(?<key>[A-Za-z_][A-Za-z0-9_.]*)\s*=(?<value>.*)$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Returns the FAML form (<c>@!Binding(...)!</c>) of a XAML attribute value <c>{Binding ...}</c> when it converts
        /// back to exactly the same XAML; otherwise null (the XAML form is kept, which FAML also accepts).
        /// </summary>
        public static string ToFamlAttributeValue(string xamlValue)
        {
            var match = XamlBinding.Match(xamlValue ?? "");
            if (!match.Success) return null;
            var options = new List<string>();
            foreach (var raw in SplitArguments(match.Groups["args"].Value))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                var option = XamlOption.Match(part);
                options.Add(option.Success ? option.Groups["key"].Value + ":" + option.Groups["value"].Value.Trim() : part);
            }
            string faml = "@!Binding(" + string.Join(", ", options) + ")!";
            return ConvertAttributeValue(faml) == xamlValue ? faml : null;
        }

        /// <summary>
        /// A literal attribute value in XAML form, or null when it is unchanged (and for expressions: markup extensions
        /// and @!Binding(...)!, where line breaks only format the text and @ has no special meaning).
        /// <list type="bullet">
        /// <item>FAML keeps line breaks written inside a literal value (XML would turn them into spaces); XAML expresses
        /// them as &amp;#10;.</item>
        /// <item>FAML's <c>@@</c> is one <c>@</c>. Pairs are read left to right like the compiler's decoding of the parsed
        /// value, where an <c>@</c> may also be written as the character reference <c>&amp;#64;</c> or <c>&amp;#x40;</c>.</item>
        /// </list>
        /// </summary>
        private static string ConvertLiteral(string value)
        {
            if (IsExpression(value) || value.IndexOfAny(LineBreakChars) < 0 && value.IndexOf('@') < 0 && value.IndexOf("&#", StringComparison.Ordinal) < 0) return null;
            var sb = new StringBuilder(value.Length);
            for (int k = 0; k < value.Length;)
            {
                char c = value[k];
                if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && k + 1 < value.Length && value[k + 1] == '\n') k++;
                    sb.Append("&#10;");
                    k++;
                    continue;
                }
                int first = AtSign(value, k);
                if (first > 0)
                {
                    int second = AtSign(value, k + first);
                    if (second > 0) { sb.Append('@'); k += first + second; continue; }
                    sb.Append(value, k, first);
                    k += first;
                    continue;
                }
                sb.Append(c);
                k++;
            }
            string converted = sb.ToString();
            return converted == value ? null : converted;
        }

        // Length of an @ at index (the character or its character reference), or 0.
        private static int AtSign(string s, int index)
        {
            if (index >= s.Length) return 0;
            if (s[index] == '@') return 1;
            if (s[index] != '&') return 0;
            foreach (var reference in AtReferences)
                if (index + reference.Length <= s.Length && string.Compare(s, index, reference, 0, reference.Length, StringComparison.OrdinalIgnoreCase) == 0) return reference.Length;
            return 0;
        }

        private static readonly string[] AtReferences = { "&#64;", "&#x40;", "&#064;", "&#x040;" };

        /// <summary>Splits binding arguments at top-level commas (not inside quotes, parentheses, brackets or braces).</summary>
        private static List<string> SplitArguments(string args)
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            char quote = '\0';
            for (int k = 0; k < args.Length; k++)
            {
                char c = args[k];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') quote = c;
                else if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth = Math.Max(0, depth - 1);
                else if (c == ',' && depth == 0) { parts.Add(args.Substring(start, k - start)); start = k + 1; }
            }
            parts.Add(args.Substring(start));
            return parts;
        }

        private static readonly char[] LineBreakChars = { '\r', '\n' };

        /// <summary>A markup extension ({...}, not the {} escape) or a FAML binding (@!...).</summary>
        public static bool IsExpression(string value)
        {
            string v = value.TrimStart();
            return v.StartsWith("@!", StringComparison.Ordinal) || v.StartsWith("{", StringComparison.Ordinal) && !v.StartsWith("{}", StringComparison.Ordinal);
        }

        /// <summary>Returns the XAML-compatible form of a FAML attribute value, or null when it is unchanged.</summary>
        private static string ConvertAttributeValue(string value)
        {
            var match = FamlBinding.Match(value);
            if (!match.Success) return null;
            var options = new List<string>();
            foreach (var raw in SplitArguments(match.Groups["args"].Value))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                var option = OptionName.Match(part);
                if (!option.Success) { options.Add(part); continue; }
                string key = option.Groups["key"].Value, optionValue = option.Groups["value"].Value.Trim();
                // FAML RelativeSource:TemplatedParent is XAML RelativeSource={RelativeSource TemplatedParent}.
                if (key == "RelativeSource" && Regex.IsMatch(optionValue, @"^\w+$")) optionValue = "{RelativeSource " + optionValue + "}";
                options.Add(key + "=" + optionValue);
            }
            return options.Count == 0 ? "{Binding}" : "{Binding " + string.Join(", ", options) + "}";
        }

        private static string FindClassNamespace(string input, int position, int length)
        {
            var match = ClassAttribute.Match(input);
            if (!match.Success) throw new FamlSyntaxException(L("!(this.namespace) には x:Class 属性が必要です。", "!(this.namespace) requires an x:Class attribute."), position, length);
            string className = match.Groups["v"].Value;
            int dot = className.LastIndexOf('.');
            if (dot <= 0) throw new FamlSyntaxException(L("!(this.namespace) には名前空間で修飾された x:Class が必要です。", "!(this.namespace) requires a namespace-qualified x:Class."), position, length);
            return className.Substring(0, dot);
        }

        private static bool StartsWith(string s, int index, string value) =>
            string.CompareOrdinal(s, index, value, 0, value.Length) == 0;
    }

    /// <summary>A rewritten region: <c>FamlStart/FamlLength</c> in the FAML text became <c>XamlStart/XamlLength</c>.</summary>
    public readonly struct FamlXamlEdit
    {
        public FamlXamlEdit(int famlStart, int famlLength, int xamlStart, int xamlLength)
        {
            FamlStart = famlStart; FamlLength = famlLength; XamlStart = xamlStart; XamlLength = xamlLength;
        }
        public int FamlStart { get; }
        public int FamlLength { get; }
        public int XamlStart { get; }
        public int XamlLength { get; }
    }

    /// <summary>A replacement in the FAML text.</summary>
    public readonly struct FamlTextChange
    {
        public FamlTextChange(int start, int length, string text) { Start = start; Length = length; Text = text; }
        public int Start { get; }
        public int Length { get; }
        public string Text { get; }
        public string ApplyTo(string faml) => faml.Substring(0, Start) + Text + faml.Substring(Start + Length);

        /// <summary>Applies non-overlapping changes given in ascending order.</summary>
        public static string Apply(string faml, IReadOnlyList<FamlTextChange> changes)
        {
            var sb = new StringBuilder(faml);
            for (int i = changes.Count - 1; i >= 0; i--)
                sb.Remove(changes[i].Start, changes[i].Length).Insert(changes[i].Start, changes[i].Text);
            return sb.ToString();
        }
    }

    /// <summary>The FAML edits equivalent to a designer change of the XAML, or the reason it was rejected.</summary>
    public sealed class FamlDesignerMapping
    {
        public static readonly FamlDesignerMapping None = new FamlDesignerMapping(Array.Empty<FamlTextChange>(), null, null);

        internal FamlDesignerMapping(IReadOnlyList<FamlTextChange> changes, string newFaml, string rejection)
        {
            Changes = changes; NewFaml = newFaml; Rejection = rejection;
        }

        internal static FamlDesignerMapping Reject(string reason) => new FamlDesignerMapping(Array.Empty<FamlTextChange>(), null, reason);

        /// <summary>Ascending, non-overlapping FAML edits (empty when nothing changed or the change was rejected).</summary>
        public IReadOnlyList<FamlTextChange> Changes { get; }
        /// <summary>The FAML after the edits (null when there are none).</summary>
        public string NewFaml { get; }
        /// <summary>Why the change was not mapped (null when it was).</summary>
        public string Rejection { get; }
    }

    /// <summary>The XAML produced from a FAML text, with position mapping in both directions.</summary>
    public sealed class FamlXamlConversion
    {
        internal FamlXamlConversion(string faml, string xaml, IReadOnlyList<FamlXamlEdit> edits)
        {
            Faml = faml; Xaml = xaml; Edits = edits;
        }

        public string Faml { get; }
        public string Xaml { get; }
        public IReadOnlyList<FamlXamlEdit> Edits { get; }

        /// <summary>Maps a FAML offset to the XAML offset; offsets inside a rewritten region map to its start, or to its end when at the end.</summary>
        public int ToXaml(int famlOffset)
        {
            int delta = 0;
            foreach (var e in Edits)
            {
                if (famlOffset < e.FamlStart) break;
                if (famlOffset < e.FamlStart + e.FamlLength) return e.XamlStart + Math.Min(famlOffset - e.FamlStart, e.XamlLength);
                delta = e.XamlStart + e.XamlLength - (e.FamlStart + e.FamlLength);
            }
            return famlOffset + delta;
        }

        /// <summary>Maps a XAML offset back to FAML; offsets inside a rewritten region map into the original region.</summary>
        public int ToFaml(int xamlOffset)
        {
            int delta = 0;
            foreach (var e in Edits)
            {
                if (xamlOffset < e.XamlStart) break;
                if (xamlOffset < e.XamlStart + e.XamlLength) return e.FamlStart + Math.Min(xamlOffset - e.XamlStart, e.FamlLength);
                delta = e.FamlStart + e.FamlLength - (e.XamlStart + e.XamlLength);
            }
            return xamlOffset + delta;
        }

        /// <summary>
        /// Maps changes of the XAML (made by the XAML designer) to equivalent changes of the FAML.
        /// <list type="bullet">
        /// <item>Lines are compared without their line breaks (LCS), so line-break normalization by the designer is not a
        /// change, and only the lines that really changed are edited (narrowed to the changed characters).</item>
        /// <item>Text outside rewritten regions is identical in both texts and maps directly; a change touching a
        /// rewritten region replaces that region. A changed <c>{Binding ...}</c> value is written back in FAML syntax when
        /// that converts to the same XAML; anything else is written in XAML syntax, which FAML accepts.</item>
        /// <item>Rewrites that would replace several FAML-only regions and most of the document (a reformat rather than
        /// an edit), and results that do not convert back to the designer's XAML, are rejected: the FAML stays the source.</item>
        /// </list>
        /// </summary>
        public FamlDesignerMapping MapXamlChanges(string newXaml)
        {
            if (newXaml == null) throw new ArgumentNullException(nameof(newXaml));
            string oldXaml = Xaml;
            if (NormalizeLineBreaks(oldXaml) == NormalizeLineBreaks(newXaml)) return FamlDesignerMapping.None;
            string documentBreak = Faml.Contains("\r\n") ? "\r\n" : "\n";
            var oldLines = SplitLines(oldXaml);
            var newLines = SplitLines(newXaml);
            var changes = new List<FamlTextChange>();
            int replacedRegions = 0, replacedFaml = 0;
            foreach (var (o0, o1, n0, n1) in DiffLines(newXaml, oldLines, newLines))
            {
                int hunkOldStart = o0 < oldLines.Count ? oldLines[o0].Start : oldXaml.Length;
                int hunkOldEnd = o1 > o0 ? oldLines[o1 - 1].End : hunkOldStart;
                int hunkNewStart = n0 < newLines.Count ? newLines[n0].Start : newXaml.Length;
                int hunkNewEnd = n1 > n0 ? newLines[n1 - 1].End : hunkNewStart;
                string oldRegion = oldXaml.Substring(hunkOldStart, hunkOldEnd - hunkOldStart);
                // New lines take the line break of the replaced lines (documents may mix CRLF and LF).
                int breakLine = o1 > o0 ? o1 - 1 : o0 - 1;
                string lineBreak = breakLine >= 0 && breakLine < oldLines.Count && oldLines[breakLine].End > oldLines[breakLine].ContentEnd
                    ? oldXaml.Substring(oldLines[breakLine].ContentEnd, oldLines[breakLine].End - oldLines[breakLine].ContentEnd)
                    : documentBreak;
                string newRegion = NormalizeLineBreaks(newXaml.Substring(hunkNewStart, hunkNewEnd - hunkNewStart)).Replace("\n", lineBreak);
                int max = Math.Min(oldRegion.Length, newRegion.Length);
                int prefix = 0;
                while (prefix < max && oldRegion[prefix] == newRegion[prefix]) prefix++;
                int suffix = 0;
                while (suffix < max - prefix && oldRegion[oldRegion.Length - 1 - suffix] == newRegion[newRegion.Length - 1 - suffix]) suffix++;
                if (prefix == oldRegion.Length && prefix == newRegion.Length) continue; // line breaks only
                int oldStart = hunkOldStart + prefix, oldEnd = hunkOldEnd - suffix;
                int newStart = prefix, newEnd = newRegion.Length - suffix;
                int touched = 0;
                foreach (var e in Edits)
                {
                    int regionEnd = e.XamlStart + e.XamlLength;
                    bool touches = oldStart < regionEnd && oldEnd > e.XamlStart || oldStart == oldEnd && oldStart > e.XamlStart && oldStart < regionEnd;
                    if (!touches) continue;
                    // Rewritten regions lie within a line, so widening stays inside the hunk's unchanged prefix/suffix.
                    if (oldStart > e.XamlStart) { newStart -= oldStart - e.XamlStart; oldStart = e.XamlStart; }
                    if (oldEnd < regionEnd) { newEnd += regionEnd - oldEnd; oldEnd = regionEnd; }
                    touched++;
                }
                if (newStart < 0 || newEnd > newRegion.Length || newEnd < newStart) return FamlDesignerMapping.Reject(L("変更箇所を FAML に対応付けられませんでした", "a change could not be aligned with the FAML"));
                string text = newRegion.Substring(newStart, newEnd - newStart);
                if (touched == 1) text = FamlXamlSyntax.ToFamlAttributeValue(text) ?? text;
                int famlStart = ToFaml(oldStart), famlEnd = ToFaml(oldEnd);
                changes.Add(new FamlTextChange(famlStart, famlEnd - famlStart, text));
                replacedRegions += touched;
                replacedFaml += famlEnd - famlStart;
            }
            if (changes.Count == 0) return FamlDesignerMapping.None;
            if (replacedRegions >= 2 && replacedFaml * 2 > Faml.Length)
                return FamlDesignerMapping.Reject(L($"デザイナーが文書の大部分を書き換えました (FAML 固有の領域 {replacedRegions} 個)", $"the designer rewrote most of the document ({replacedRegions} FAML-only regions)"));
            string newFaml = FamlTextChange.Apply(Faml, changes);
            string roundTrip;
            try { roundTrip = FamlXamlSyntax.Convert(newFaml).Xaml; }
            catch (FamlSyntaxException ex) { return FamlDesignerMapping.Reject(L("結果が有効な FAML ではありません: ", "the result is not valid FAML: ") + ex.Message); }
            if (NormalizeLineBreaks(roundTrip) != NormalizeLineBreaks(newXaml)) return FamlDesignerMapping.Reject(L("結果をデザイナーの XAML に戻せません", "the result does not convert back to the designer's XAML"));
            return new FamlDesignerMapping(changes, newFaml, null);
        }

        public static string NormalizeLineBreaks(string text) => text?.Replace("\r\n", "\n").Replace('\r', '\n');

        private readonly struct Line
        {
            public Line(int start, int contentEnd, int end) { Start = start; ContentEnd = contentEnd; End = end; }
            public int Start { get; }
            public int ContentEnd { get; }
            public int End { get; }
        }

        private static List<Line> SplitLines(string text)
        {
            var lines = new List<Line>();
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\n' && text[i] != '\r') continue;
                int contentEnd = i;
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                lines.Add(new Line(start, contentEnd, i + 1));
                start = i + 1;
            }
            if (start < text.Length) lines.Add(new Line(start, text.Length, text.Length));
            return lines;
        }

        /// <summary>Changed line ranges (old [o0, o1) became new [n0, n1)), comparing line contents without line breaks.</summary>
        private IEnumerable<(int, int, int, int)> DiffLines(string newXaml, List<Line> oldLines, List<Line> newLines)
        {
            string Old(int i) => Xaml.Substring(oldLines[i].Start, oldLines[i].ContentEnd - oldLines[i].Start);
            string New(int i, string source) => source.Substring(newLines[i].Start, newLines[i].ContentEnd - newLines[i].Start);
            int head = 0, oldTail = oldLines.Count, newTail = newLines.Count;
            while (head < oldTail && head < newTail && Old(head) == New(head, newXaml)) head++;
            while (oldTail > head && newTail > head && Old(oldTail - 1) == New(newTail - 1, newXaml)) { oldTail--; newTail--; }
            int n = oldTail - head, m = newTail - head;
            if (n == 0 && m == 0) yield break;
            if ((long)n * m > 4_000_000 || n == 0 || m == 0) { yield return (head, oldTail, head, newTail); yield break; }
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = Old(head + i) == New(head + j, newXaml) ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int a = 0, b = 0, runA = 0, runB = 0;
            bool inRun = false;
            while (a < n || b < m)
            {
                if (a < n && b < m && Old(head + a) == New(head + b, newXaml))
                {
                    if (inRun) { yield return (head + runA, head + a, head + runB, head + b); inRun = false; }
                    a++; b++;
                    continue;
                }
                if (!inRun) { runA = a; runB = b; inRun = true; }
                if (b < m && (a == n || lcs[a, b + 1] >= lcs[a + 1, b])) b++; else a++;
            }
            if (inRun) yield return (head + runA, head + n, head + runB, head + m);
        }
        /// <summary>True when the FAML offset lies in text copied unchanged into the XAML (not inside a rewritten region).</summary>
        public bool IsVerbatim(int famlOffset)
        {
            foreach (var e in Edits)
                if (famlOffset >= e.FamlStart && famlOffset < e.FamlStart + e.FamlLength) return false;
            return true;
        }
    }

    /// <summary>Malformed FAML-only syntax, with the offending FAML span.</summary>
    public sealed class FamlSyntaxException : FormatException
    {
        public FamlSyntaxException(string message, int start, int length) : base(message)
        {
            Start = start; Length = Math.Max(1, length);
        }
        public int Start { get; }
        public int Length { get; }
    }
}
