using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Faml.VisualStudio;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>A .faml file: its text, the XAML-compatible conversion and a few facts about it.</summary>
    public sealed class FamlDocument
    {
        public const int MaxPreviewLength = 2 * 1024 * 1024;   // larger files: source only (not converted or parsed)
        public const int MaxSourceLength = 8 * 1024 * 1024;    // characters of the source shown at most
        public const string FamlDirectives = "urn:faml";

        private FamlDocument() { }

        public string Path { get; private set; }
        public string Faml { get; private set; }
        public string Xaml { get; private set; }
        public string ConversionError { get; private set; }
        public XDocument Tree { get; private set; }
        public string RootName { get; private set; } = "";
        public string ClassName { get; private set; } = "";
        public int Elements { get; private set; }
        public int FamlBindings { get; private set; }
        public int Bindings { get; private set; }
        public int Deferred { get; private set; }
        public bool AsyncResources { get; private set; }
        public bool IsApplication => RootName == "Application";
        public bool IsResourceDictionary => RootName == "ResourceDictionary";
        public long Length { get; private set; }
        /// <summary>The file is larger than <see cref="MaxPreviewLength"/>: only its source (up to <see cref="MaxSourceLength"/>) is shown.</summary>
        public bool TooLarge => Length > MaxPreviewLength;
        public bool SourceTruncated { get; private set; }
        private FamlXamlConversion _conversion;
        private int[] _xamlLines;

        public static FamlDocument Load(string path)
        {
            var document = new FamlDocument { Path = path };
            var info = new FileInfo(path);
            document.Length = info.Length;
            document.Faml = ReadText(path, MaxSourceLength, out bool truncated);
            document.SourceTruncated = truncated;
            document.FamlBindings = Regex.Matches(document.Faml, @"@!Binding\(").Count;
            if (document.TooLarge) return document;   // source only: never converted, parsed or previewed
            try
            {
                // As XAML tools read it (@@ decoded, line breaks in literal values written as &#10;).
                document._conversion = FamlXamlSyntax.Convert(document.Faml);
                document.Xaml = document._conversion.Xaml;
                document.Tree = Parse(document.Xaml);
                var root = document.Tree.Root;
                document.RootName = root.Name.LocalName;
                document.ClassName = (string)root.Attributes().FirstOrDefault(a => a.Name.LocalName == "Class" && a.Name.NamespaceName == SafeXamlPreview.X) ?? "";
                document.Elements = root.DescendantsAndSelf().Count(e => !e.Name.LocalName.Contains("."));
                document.Bindings = root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Count(a => a.Value.TrimStart().StartsWith("{Binding", StringComparison.Ordinal));
                document.Deferred = root.DescendantsAndSelf().Count(e => (string)e.Attribute(XName.Get("Defer", FamlDirectives)) is string d && d.Equals("True", StringComparison.OrdinalIgnoreCase));
                document.AsyncResources = root.Descendants().Any(e => (string)e.Attribute(XName.Get("Async", FamlDirectives)) is string d && d.Equals("True", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is FamlSyntaxException || ex is XmlException)
            {
                document.ConversionError = ex.Message;
            }
            return document;
        }

        /// <summary>The FAML line of a position in <see cref="Xaml"/> (1-based line and column, as XML line info gives them).</summary>
        public int FamlLine(int xamlLine, int xamlColumn)
        {
            if (_conversion == null) return xamlLine;
            if (_xamlLines == null)
            {
                var starts = new System.Collections.Generic.List<int> { 0 };
                for (int i = 0; i < Xaml.Length; i++)
                    if (Xaml[i] == '\n' || Xaml[i] == '\r' && (i + 1 >= Xaml.Length || Xaml[i + 1] != '\n')) starts.Add(i + 1);
                _xamlLines = starts.ToArray();
            }
            if (xamlLine < 1 || xamlLine > _xamlLines.Length) return xamlLine;
            int offset = Math.Min(Xaml.Length, _xamlLines[xamlLine - 1] + Math.Max(0, xamlColumn - 1));
            int famlOffset = Math.Max(0, Math.Min(Faml.Length, _conversion.ToFaml(offset)));
            int line = 1;
            for (int i = 0; i < famlOffset; i++)
                if (Faml[i] == '\n' || Faml[i] == '\r' && (i + 1 >= Faml.Length || Faml[i + 1] != '\n')) line++;
            return line;
        }

        public static XDocument Parse(string xml)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(xml), settings))
                return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }

        // UTF-8 unless a BOM says otherwise (FAML files are XML text); at most maxChars characters.
        internal static string ReadText(string path, int maxChars, out bool truncated)
        {
            using (var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
            {
                var buffer = new char[81920];
                var text = new StringBuilder();
                int read;
                while (text.Length < maxChars && (read = reader.Read(buffer, 0, Math.Min(buffer.Length, maxChars - text.Length))) > 0) text.Append(buffer, 0, read);
                truncated = reader.Peek() >= 0;
                return text.ToString();
            }
        }
    }
}
