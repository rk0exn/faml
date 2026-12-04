using System.Text;
using System.Text.RegularExpressions;
using static FamlText;

static class FamlSyntax
{
    static readonly char[] LineBreaks = ['\r', '\n'];

    /// <summary>A markup extension ({...}, not the {} escape) or a FAML binding (@!...).</summary>
    public static bool IsExpression(string value)
    {
        string v = value.TrimStart();
        return v.StartsWith("@!", StringComparison.Ordinal) || v.StartsWith('{') && !v.StartsWith("{}", StringComparison.Ordinal);
    }

    public static string NormalizeNamespaces(string input)
    {
        var result = new StringBuilder(input.Length);
        bool inTag = false; char quote = '\0';
        for (int i = 0; i < input.Length;)
        {
            if (!inTag && (input.AsSpan(i).StartsWith("<!--") || input.AsSpan(i).StartsWith("<![CDATA[") || input.AsSpan(i).StartsWith("<?")))
            {
                string end = input.AsSpan(i).StartsWith("<!--") ? "-->" : input.AsSpan(i).StartsWith("<![CDATA[") ? "]]>" : "?>";
                int stop = input.IndexOf(end, i, StringComparison.Ordinal);
                if (stop < 0) throw new FamlException(L("XML のコメント、CDATA、または処理命令が閉じられていません。", "Unterminated XML comment, CDATA, or processing instruction."));
                stop += end.Length; result.Append(input, i, stop - i); i = stop; continue;
            }
            char c = input[i];
            if (!inTag && c == '<') inTag = true;
            else if (inTag && quote == '\0' && c == '>') inTag = false;
            else if (inTag && quote == '\0' && (c == '"' || c == '\''))
            {
                // An attribute value. FAML keeps line breaks written inside a literal value (XML would turn them into
                // spaces): each becomes &#10;, and as many line breaks follow the closing quote, so every later line
                // keeps its number in diagnostics. Markup extensions and @!Binding(...)! are left unchanged: line
                // breaks there only format the expression.
                int close = input.IndexOf(c, i + 1);
                if (close < 0) { result.Append(input, i, input.Length - i); break; }
                string raw = input.Substring(i + 1, close - i - 1);
                result.Append(c);
                int breaks = 0;
                if (raw.IndexOfAny(LineBreaks) >= 0 && !IsExpression(raw))
                {
                    for (int k = 0; k < raw.Length; k++)
                    {
                        if (raw[k] is '\r' or '\n')
                        {
                            if (raw[k] == '\r' && k + 1 < raw.Length && raw[k + 1] == '\n') k++;
                            result.Append("&#10;");
                            breaks++;
                        }
                        else result.Append(raw[k]);
                    }
                }
                else result.Append(raw);
                result.Append(c).Append('\n', breaks);
                i = close + 1;
                continue;
            }
            if (inTag && quote == '\0' && c == '@' && (i == 0 || char.IsWhiteSpace(input[i - 1])) && input.AsSpan(i).StartsWith("@xmlns"))
            {
                int start = ++i, directive = start - 1;
                while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] != '=' && input[i] != '>' && input[i] != '/') i++;
                string name = input[start..i];
                if (!Regex.IsMatch(name, @"^xmlns(?::[A-Za-z_][\w.-]*)?$")) throw new FamlException(L($"名前空間ディレクティブ @{name} が不正です。", $"Invalid namespace directive @{name}."));
                while (i < input.Length && char.IsWhiteSpace(input[i])) i++;
                if (i >= input.Length) throw new FamlException(L("名前空間ディレクティブの値がありません。", "Missing namespace directive value."));
                string value;
                if (input[i] is '"' or '\'')
                {
                    char q = input[i++]; int valueStart = i;
                    while (i < input.Length && input[i] != q) i++;
                    if (i == input.Length) throw new FamlException(L("名前空間ディレクティブの値が閉じられていません。", "Unterminated namespace directive value."));
                    value = input[valueStart..i++];
                }
                else
                {
                    int valueStart = i;
                    while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] != '>' && !(input[i] == '/' && i + 1 < input.Length && input[i + 1] == '>')) i++;
                    value = input[valueStart..i];
                    if (value.Length == 0) throw new FamlException(L("名前空間ディレクティブの値がありません。", "Missing namespace directive value."));
                }
                if (value == "!(this.namespace)") value = "urn:faml:this-namespace";
                else if (value.StartsWith('!')) value = "urn:faml:assembly:" + value[1..];
                result.Append(name).Append("=\"").Append(System.Security.SecurityElement.Escape(value)).Append('"');
                // The directive may span lines (name and value on separate lines): keep every later line's number.
                int lines = 0;
                for (int k = directive; k < i; k++) if (input[k] == '\n' || input[k] == '\r' && (k + 1 >= input.Length || input[k + 1] != '\n')) lines++;
                result.Append('\n', lines);
                continue;
            }
            result.Append(c); i++;
        }
        return result.ToString();
    }
}
