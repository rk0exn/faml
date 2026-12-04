using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.VisualStudio.Language.StandardClassification;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace Faml.VisualStudio
{
    /// <summary>
    /// The FAML editor: .faml keeps its FAML syntax in the editor (it is not handed to the XAML language service,
    /// which would report FAML-only syntax as invalid markup). Preview and IntelliSense use the XAML produced by
    /// <see cref="FamlXamlSyntax.Convert"/>; see <see cref="FamlPreviewManager"/> and <see cref="FamlCompletionSourceProvider"/>.
    /// </summary>
    internal static class FamlContentTypes
    {
        public const string Faml = "FAML";

        [Export]
        [Name(Faml)]
        [BaseDefinition("code")]
        internal static ContentTypeDefinition FamlContentType = null;

        [Export]
        [FileExtension(".faml")]
        [ContentType(Faml)]
        internal static FileExtensionToContentTypeDefinition FamlFileExtension = null;
    }

    /// <summary>Caches the FAML→XAML conversion per snapshot; shared by diagnostics, preview and IntelliSense.</summary>
    internal sealed class FamlDocumentState
    {
        private ITextSnapshot _snapshot;
        private FamlXamlConversion _conversion;
        private FamlSyntaxException _error;

        public static FamlDocumentState For(ITextBuffer buffer) => buffer.Properties.GetOrCreateSingletonProperty(() => new FamlDocumentState());

        /// <summary>The file path of the document in the buffer, or null.</summary>
        public static string PathOf(ITextBuffer buffer) =>
            buffer.Properties.TryGetProperty(typeof(ITextDocument), out ITextDocument document) ? document.FilePath : null;

        /// <summary>Returns the conversion of <paramref name="snapshot"/>, or null with <paramref name="error"/> when the FAML-only syntax is malformed.</summary>
        public FamlXamlConversion Get(ITextSnapshot snapshot, out FamlSyntaxException error)
        {
            lock (this)
            {
                if (_snapshot != snapshot)
                {
                    _snapshot = snapshot;
                    try { _conversion = FamlXamlSyntax.Convert(snapshot.GetText()); _error = null; }
                    catch (FamlSyntaxException ex) { _conversion = null; _error = ex; }
                }
                error = _error;
                return _conversion;
            }
        }
    }

    [Export(typeof(IClassifierProvider))]
    [ContentType(FamlContentTypes.Faml)]
    internal sealed class FamlClassifierProvider : IClassifierProvider
    {
        [Import] internal IClassificationTypeRegistryService Registry = null;
        [Import] internal IStandardClassificationService Standard = null;

        public IClassifier GetClassifier(ITextBuffer buffer) =>
            buffer.Properties.GetOrCreateSingletonProperty(() => new FamlClassifier(buffer, Registry, Standard));
    }

    /// <summary>
    /// Colors FAML with the XAML editor's classifications when they are available (so the user's XAML colors
    /// apply), otherwise with the standard classifications. FAML-only syntax is colored like XAML markup extensions.
    /// </summary>
    internal sealed class FamlClassifier : IClassifier
    {
        private static readonly Regex Token = new Regex(
            @"(?<comment><!--.*?-->)" +
            @"|(?<pi><\?.*?\?>)" +
            @"|(?<cdata><!\[CDATA\[.*?\]\]>)" +
            @"|(?<open></?)(?<element>[A-Za-z_][\w.:-]*)" +
            @"|(?<directive>@xmlns(?::[A-Za-z_][\w.-]*)?)(?<dirspace>\s+)(?<dirvalue>""[^""]*""|'[^']*'|[^\s>/]+)" +
            @"|(?<attribute>[A-Za-z_][\w.:-]*)(?=\s*=)" +
            @"|(?<value>""[^""]*""|'[^']*')" +
            @"|(?<close>/?>)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex FamlValue = new Regex(@"^.@!Binding\(.*\)!.$|!\(this\.namespace\)|^.?!|@@", RegexOptions.CultureInvariant | RegexOptions.Singleline);

        private readonly ITextBuffer _buffer;
        private readonly IClassificationType _delimiter, _element, _attribute, _value, _comment, _famlSyntax, _text;
        private ITextSnapshot _snapshot;
        private List<ClassificationSpan> _spans;

        public FamlClassifier(ITextBuffer buffer, IClassificationTypeRegistryService registry, IStandardClassificationService standard)
        {
            _buffer = buffer;
            IClassificationType Pick(IClassificationType fallback, params string[] names)
            {
                foreach (var n in names) { var t = registry.GetClassificationType(n); if (t != null) return t; }
                return fallback;
            }
            _delimiter = Pick(standard.Operator, "XAML Delimiter", "XML Delimiter");
            _element = Pick(standard.Keyword, "XAML Name", "XML Name");
            _attribute = Pick(standard.Identifier, "XAML Attribute", "XML Attribute");
            _value = Pick(standard.StringLiteral, "XAML Attribute Value", "XML Attribute Value");
            _comment = Pick(standard.Comment, "XAML Comment", "XML Comment");
            _famlSyntax = Pick(standard.PreprocessorKeyword, "XAML Markup Extension Class", "XAML Keyword");
            _text = Pick(standard.Other, "XAML Text", "XML Text");
            buffer.Changed += (s, e) => ClassificationChanged?.Invoke(this, new ClassificationChangedEventArgs(new SnapshotSpan(e.After, 0, e.After.Length)));
        }

        public event EventHandler<ClassificationChangedEventArgs> ClassificationChanged;

        public IList<ClassificationSpan> GetClassificationSpans(SnapshotSpan span)
        {
            var all = Classify(span.Snapshot);
            var result = new List<ClassificationSpan>();
            foreach (var c in all) if (c.Span.IntersectsWith(span)) result.Add(c);
            return result;
        }

        private List<ClassificationSpan> Classify(ITextSnapshot snapshot)
        {
            lock (this)
            {
                if (_snapshot == snapshot) return _spans;
                var spans = new List<ClassificationSpan>();
                string text = snapshot.GetText();
                void Add(Group g, IClassificationType type) { if (g.Success && g.Length > 0) spans.Add(new ClassificationSpan(new SnapshotSpan(snapshot, g.Index, g.Length), type)); }
                foreach (Match m in Token.Matches(text))
                {
                    Add(m.Groups["comment"], _comment);
                    Add(m.Groups["pi"], _comment);
                    Add(m.Groups["cdata"], _text);
                    Add(m.Groups["open"], _delimiter);
                    Add(m.Groups["element"], _element);
                    Add(m.Groups["directive"], _famlSyntax);
                    Add(m.Groups["dirvalue"], m.Groups["dirvalue"].Value.StartsWith("!", StringComparison.Ordinal) ? _famlSyntax : _value);
                    Add(m.Groups["attribute"], _attribute);
                    if (m.Groups["value"].Success) Add(m.Groups["value"], FamlValue.IsMatch(m.Groups["value"].Value) ? _famlSyntax : _value);
                    Add(m.Groups["close"], _delimiter);
                }
                _snapshot = snapshot;
                _spans = spans;
                return spans;
            }
        }
    }

    [Export(typeof(ITaggerProvider))]
    [ContentType(FamlContentTypes.Faml)]
    [TagType(typeof(IErrorTag))]
    internal sealed class FamlErrorTaggerProvider : ITaggerProvider
    {
        public ITagger<T> CreateTagger<T>(ITextBuffer buffer) where T : ITag =>
            buffer.Properties.GetOrCreateSingletonProperty(() => new FamlErrorTagger(buffer)) as ITagger<T>;
    }

    /// <summary>
    /// FAML diagnostics while typing: malformed FAML-only syntax and XML errors of the converted document (at once),
    /// and unknown types, properties, events and property elements (<see cref="FamlValidator"/>, against the
    /// project's WPF types), computed in the background shortly after typing stops. Positions are mapped back to the
    /// FAML text. Valid FAML syntax is never reported.
    /// </summary>
    internal sealed class FamlErrorTagger : ITagger<IErrorTag>
    {
        private readonly ITextBuffer _buffer;
        private ITextSnapshot _snapshot;
        private List<ITagSpan<IErrorTag>> _tags;
        // Semantic diagnostics: of _semanticSnapshot, translated to later snapshots until they are recomputed.
        private ITextSnapshot _semanticSnapshot;
        private List<ITagSpan<IErrorTag>> _semanticTags = new List<ITagSpan<IErrorTag>>();
        private System.Threading.CancellationTokenSource _pending;

        public FamlErrorTagger(ITextBuffer buffer)
        {
            _buffer = buffer;
            buffer.Changed += (s, e) => TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(e.After, 0, e.After.Length)));
        }

        public event EventHandler<SnapshotSpanEventArgs> TagsChanged;

        public IEnumerable<ITagSpan<IErrorTag>> GetTags(NormalizedSnapshotSpanCollection spans)
        {
            if (spans.Count == 0) yield break;
            var snapshot = spans[0].Snapshot;
            List<ITagSpan<IErrorTag>> tags, semantic;
            ITextSnapshot semanticSnapshot;
            lock (this)
            {
                if (_snapshot != snapshot) { _tags = Compute(snapshot); _snapshot = snapshot; }
                tags = _tags;
                semantic = _semanticTags;
                semanticSnapshot = _semanticSnapshot;
            }
            foreach (var t in tags)
                foreach (var s in spans)
                    if (t.Span.IntersectsWith(s) || t.Span.Length == 0) { yield return t; break; }
            if (tags.Count > 0 || semanticSnapshot == null || semanticSnapshot.TextBuffer != snapshot.TextBuffer || semanticSnapshot.Version.VersionNumber > snapshot.Version.VersionNumber) yield break;
            foreach (var t in semantic)
            {
                var span = t.Span.TranslateTo(snapshot, SpanTrackingMode.EdgeInclusive);
                foreach (var s in spans)
                    if (span.IntersectsWith(s) || span.Length == 0) { yield return new TagSpan<IErrorTag>(span, t.Tag); break; }
            }
        }

        private List<ITagSpan<IErrorTag>> Compute(ITextSnapshot snapshot)
        {
            var tags = new List<ITagSpan<IErrorTag>>();
            var conversion = FamlDocumentState.For(_buffer).Get(snapshot, out var syntaxError);
            if (syntaxError != null)
            {
                tags.Add(Tag(snapshot, syntaxError.Start, syntaxError.Length, "FAML: " + syntaxError.Message));
                return tags;
            }
            try
            {
                using (var reader = XmlReader.Create(new StringReader(conversion.Xaml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    while (reader.Read()) { }
            }
            catch (XmlException ex)
            {
                int xamlOffset = OffsetOf(conversion.Xaml, ex.LineNumber, ex.LinePosition);
                int famlOffset = Math.Min(conversion.ToFaml(xamlOffset), snapshot.Length);
                tags.Add(Tag(snapshot, famlOffset, 1, "FAML: " + ex.Message));
                return tags;
            }
            ScheduleSemantic(snapshot, conversion);
            return tags;
        }

        // Names are checked 300 ms after the last change, off the UI thread (the first check loads the project's types).
        private void ScheduleSemantic(ITextSnapshot snapshot, FamlXamlConversion conversion)
        {
            _pending?.Cancel();
            var cancellation = _pending = new System.Threading.CancellationTokenSource();
            string path = FamlDocumentState.PathOf(_buffer);
            System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(300, cancellation.Token).ConfigureAwait(false);
                var tags = new List<ITagSpan<IErrorTag>>();
                var catalog = FamlTypeCatalog.ForDocument(path);
                foreach (var d in FamlValidator.Validate(conversion.Xaml, catalog))
                {
                    if (cancellation.IsCancellationRequested) return;
                    int xamlOffset = OffsetOf(conversion.Xaml, d.Line, d.Column);
                    int famlOffset = Math.Min(conversion.ToFaml(xamlOffset), snapshot.Length);
                    tags.Add(Tag(snapshot, famlOffset, d.Length, "FAML: " + d.Message, PredefinedErrorTypeNames.SyntaxError));
                }
                lock (this)
                {
                    if (cancellation.IsCancellationRequested) return;
                    _semanticSnapshot = snapshot;
                    _semanticTags = tags;
                }
                var current = _buffer.CurrentSnapshot;
                TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(current, 0, current.Length)));
            }, cancellation.Token).ContinueWith(t => { _ = t.Exception; }, System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
        }

        private static TagSpan<IErrorTag> Tag(ITextSnapshot snapshot, int start, int length, string message) =>
            Tag(snapshot, start, length, message, PredefinedErrorTypeNames.SyntaxError);

        private static TagSpan<IErrorTag> Tag(ITextSnapshot snapshot, int start, int length, string message, string errorType)
        {
            start = Math.Max(0, Math.Min(start, snapshot.Length));
            length = Math.Max(0, Math.Min(length, snapshot.Length - start));
            if (length == 0 && start > 0) { start--; length = 1; }
            return new TagSpan<IErrorTag>(new SnapshotSpan(snapshot, start, length), new ErrorTag(errorType, message));
        }

        // Line/column (1-based, as XmlException reports them) to an offset; CRLF, CR and LF all end a line, as in XML.
        internal static int OffsetOf(string text, int line, int column)
        {
            int offset = 0;
            for (int l = 1; l < line && offset < text.Length; l++)
            {
                int next = text.IndexOfAny(LineEnds, offset);
                if (next < 0) return text.Length;
                offset = next + (text[next] == '\r' && next + 1 < text.Length && text[next + 1] == '\n' ? 2 : 1);
            }
            return Math.Min(text.Length, offset + Math.Max(0, column - 1));
        }

        private static readonly char[] LineEnds = { '\r', '\n' };
    }
}
