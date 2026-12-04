using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>
    /// Read-only source view with FAML-aware highlighting: elements, attributes, values, comments, entities,
    /// markup extensions ({Binding ...}), directives (x:, faml:, mc:, d:) and FAML's own syntax
    /// (@xmlns, @!Binding(...)!, @@), which also works for the converted XAML.
    /// </summary>
    internal static class CodeView
    {
        private const int HighlightLimit = 200_000;   // larger texts are shown without highlighting
        private static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas, MS Gothic");

        public static FrameworkElement Create(string text, Palette palette)
        {
            if (text.Length > HighlightLimit)
                return new TextBox
                {
                    Text = text, IsReadOnly = true, FontFamily = Mono, FontSize = 12.5, Background = palette.Code, Foreground = palette.Text,
                    BorderThickness = new Thickness(0), Padding = new Thickness(8), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
            var paragraph = new Paragraph { Margin = new Thickness(0) };
            new Highlighter(text, paragraph, palette).Run();
            int longest = 0;
            foreach (var line in text.Split('\n')) longest = Math.Max(longest, line.Length);
            var document = new FlowDocument(paragraph)
            {
                FontFamily = Mono, FontSize = 12.5, Foreground = palette.Text, Background = palette.Code, PagePadding = new Thickness(12),
                PageWidth = Math.Min(1_000_000, Math.Max(400, longest * 7.8 + 48)),   // no wrapping: one source line per line
            };
            return new RichTextBox
            {
                Document = document, IsReadOnly = true, IsReadOnlyCaretVisible = false, Background = palette.Code, Foreground = palette.Text,
                BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
        }

        private sealed class Highlighter
        {
            private readonly string _s;
            private readonly Paragraph _p;
            private readonly Palette _c;
            private int _i;

            public Highlighter(string text, Paragraph paragraph, Palette palette) { _s = text.Replace("\r\n", "\n"); _p = paragraph; _c = palette; }

            public void Run()
            {
                while (_i < _s.Length)
                {
                    if (At("<!--")) Until("-->", _c.Comment);
                    else if (At("<![CDATA[")) Until("]]>", _c.Value);
                    else if (At("<?")) Until("?>", _c.Directive);
                    else if (_s[_i] == '<') Tag();
                    else if (_s[_i] == '&') Entity();
                    else
                    {
                        int start = _i;
                        while (_i < _s.Length && _s[_i] != '<' && _s[_i] != '&') _i++;
                        Emit(start, _c.Text);
                    }
                }
            }

            private void Tag()
            {
                int start = _i++;
                if (_i < _s.Length && _s[_i] == '/') _i++;
                Emit(start, _c.Punctuation);
                start = _i;
                while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && _s[_i] != '>' && _s[_i] != '/') _i++;
                Emit(start, _c.Element);
                while (_i < _s.Length)
                {
                    char ch = _s[_i];
                    if (char.IsWhiteSpace(ch)) { start = _i; while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; Emit(start, _c.Text); }
                    else if (ch == '>') { _i++; Emit(_i - 1, _c.Punctuation); return; }
                    else if (ch == '/' || ch == '=') { _i++; Emit(_i - 1, _c.Punctuation); }
                    else if (ch == '"' || ch == '\'') Value();
                    else if (ch == '@')
                    {
                        // FAML: @xmlns / @xmlns:p, followed by an unquoted or quoted value.
                        start = _i;
                        while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && _s[_i] != '>') _i++;
                        Emit(start, _c.Faml);
                        start = _i;
                        while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
                        Emit(start, _c.Text);
                        if (_i < _s.Length && (_s[_i] == '"' || _s[_i] == '\'')) Value();
                        else { start = _i; while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && _s[_i] != '>') _i++; Emit(start, _c.Faml); }
                    }
                    else
                    {
                        start = _i;
                        while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && _s[_i] != '=' && _s[_i] != '>' && _s[_i] != '/') _i++;
                        string name = _s.Substring(start, _i - start);
                        Emit(start, name.Contains(":") ? _c.Directive : _c.Attribute);
                    }
                }
            }

            private void Value()
            {
                char quote = _s[_i];
                int end = _s.IndexOf(quote, _i + 1);
                end = end < 0 ? _s.Length : end + 1;
                string inner = _s.Substring(_i + 1, Math.Max(0, end - _i - 2)).TrimStart();
                var brush = inner.StartsWith("@!Binding(", StringComparison.Ordinal) ? _c.Faml
                    : inner.StartsWith("{", StringComparison.Ordinal) && !inner.StartsWith("{}", StringComparison.Ordinal) ? _c.Extension : _c.Value;
                int start = _i;
                _i = end;
                Emit(start, brush);
            }

            private void Entity()
            {
                int start = _i;
                int end = _s.IndexOf(';', _i);
                _i = end < 0 || end - _i > 12 ? _i + 1 : end + 1;
                Emit(start, _c.Entity);
            }

            private bool At(string token) => string.CompareOrdinal(_s, _i, token, 0, token.Length) == 0;

            private void Until(string end, Brush brush)
            {
                int start = _i;
                int stop = _s.IndexOf(end, _i + 2, StringComparison.Ordinal);
                _i = stop < 0 ? _s.Length : stop + end.Length;
                Emit(start, brush);
            }

            // Adds [start, _i) in one color; source line breaks become LineBreak elements.
            private void Emit(int start, Brush brush)
            {
                if (_i <= start) return;
                string text = _s.Substring(start, _i - start);
                int from = 0;
                for (int nl = text.IndexOf('\n'); ; nl = text.IndexOf('\n', from))
                {
                    string part = nl < 0 ? text.Substring(from) : text.Substring(from, nl - from);
                    if (part.Length > 0) _p.Inlines.Add(new System.Windows.Documents.Run(part) { Foreground = brush });
                    if (nl < 0) break;
                    _p.Inlines.Add(new LineBreak());
                    from = nl + 1;
                }
            }
        }
    }
}
