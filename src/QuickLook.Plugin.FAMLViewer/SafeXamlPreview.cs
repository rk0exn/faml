using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;
using static FamlText;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>The XAML that may be loaded for a preview, and what was removed to make it safe.</summary>
    public sealed class SanitizedXaml
    {
        public string Xaml { get; internal set; }
        public string RootName { get; internal set; } = "";
        public bool WasWindow { get; internal set; }
        public string Title { get; internal set; }
        public string ClassName { get; internal set; }
        public double Width { get; internal set; } = double.NaN;
        public double Height { get; internal set; } = double.NaN;
        public List<string> Removed { get; } = new List<string>();
    }

    /// <summary>The document is not previewed (too deep, too large, ...); the message says why.</summary>
    public sealed class PreviewRejectedException : InvalidOperationException
    {
        public PreviewRejectedException(string message) : base(message) { }
    }

    /// <summary>
    /// Makes a FAML/XAML document safe to load in the QuickLook process and loads it.
    /// QuickLook previews files of unknown origin, and loading arbitrary XAML can run code (ObjectDataProvider,
    /// x:Static, custom types from any assembly) or reach the network and file shares (image sources, font and
    /// cursor files, UNC paths leak credentials). The preview therefore keeps only a whitelist of WPF visual types
    /// and inert markup, and removes everything else before XamlReader sees the document:
    ///   - elements: only WPF types from the visual namespaces (controls, panels, shapes, media, documents, styles,
    ///     templates, triggers, animations); custom (clr-namespace) types become labelled placeholders; data
    ///     providers, Window/Frame/WebBrowser/MediaElement and sound actions are removed; x:Code and x:XData too;
    ///   - attributes: event handlers, x:Class and other code directives, design-time and FAML directives,
    ///     attached properties of unknown owners, URI/file/UNC values (Source, ImageSource, NavigateUri, FontUri,
    ///     Icon, cursor and font files), and markup extensions other than Binding (without Source/Converter),
    ///     TemplateBinding, StaticResource, DynamicResource, RelativeSource, x:Null and x:Type of WPF types;
    ///   - namespaces other than the WPF presentation and XAML namespaces are dropped, so no assembly is loaded.
    /// Bindings stay inert (no DataContext), and the result is shown read-only inside the viewer.
    /// </summary>
    public static class SafeXamlPreview
    {
        public const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        public const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
        private const string D = "http://schemas.microsoft.com/expression/blend/2008";
        private const string MC = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        private static readonly XNamespace Pn = P, Xn = X;

        private static readonly string[] VisualNamespaces =
        {
            "System.Windows", "System.Windows.Controls", "System.Windows.Controls.Primitives", "System.Windows.Documents",
            "System.Windows.Shapes", "System.Windows.Media", "System.Windows.Media.Effects", "System.Windows.Media.Animation",
            "System.Windows.Shell", "System.Windows.Input",
        };

        // Types that can act (load data, run methods, navigate, play media) or open windows.
        private static readonly HashSet<string> DeniedTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Window", "NavigationWindow", "Page", "Frame", "WebBrowser", "MediaElement", "MediaTimeline", "MediaPlayer",
            "SoundPlayerAction", "Application", "PrintDialog", "DocumentReference", "PageContent", "FixedDocumentSequence",
            "EventSetter", "XamlReader", "XamlWriter", "Clipboard", "DataObject", "ContentElement",
            // Builds arbitrary element types from a Type value (bypasses the element allowlist).
            "FrameworkElementFactory",
            // Animations started by events: errors surface later on the host's dispatcher, outside the preview's handler.
            "EventTrigger", "BeginStoryboard", "Storyboard",
        };

        // Properties never kept, in any syntax (attribute, property element, setter): data-binding plumbing that runs
        // code or reaches outside the preview, and popups that would open over the screen.
        private static readonly HashSet<string> DeniedProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "Converter", "ConverterParameter", "ConverterCulture", "XPath", "AsyncState", "BindsDirectlyToSource", "AncestorType",
            "IsOpen", "IsDropDownOpen", "IsSubmenuOpen",
        };

        private const int MaxDepth = 256;   // deeper documents are not previewed (recursion in XamlReader and layout)
        [ThreadStatic] private static Func<int, int, int> _lineMap;

        private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.Ordinal)
        {
            "Binding", "TemplateBinding", "StaticResource", "DynamicResource", "RelativeSource", "x:Null", "x:Type",
        };

        // Properties whose values are locations (files, URLs) whatever their text looks like.
        private static readonly HashSet<string> LocationProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "Source", "ImageSource", "UriSource", "NavigateUri", "FontUri", "BaseUri", "Icon", "StreamSource", "SourceName",
        };

        private static readonly HashSet<string> KeptDirectives = new HashSet<string>(StringComparer.Ordinal) { "Name", "Key", "Uid", "Shared" };

        // Window properties carried over to the Border that replaces it (window-only ones are dropped).
        private static readonly Dictionary<string, string> WindowCarry = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Background"] = "Background", ["Padding"] = "Padding", ["BorderBrush"] = "BorderBrush", ["BorderThickness"] = "BorderThickness",
            ["Foreground"] = "TextElement.Foreground", ["FontFamily"] = "TextElement.FontFamily", ["FontSize"] = "TextElement.FontSize",
            ["FontWeight"] = "TextElement.FontWeight", ["FontStyle"] = "TextElement.FontStyle", ["FlowDirection"] = "FlowDirection",
            ["UseLayoutRounding"] = "UseLayoutRounding", ["SnapsToDevicePixels"] = "SnapsToDevicePixels",
        };

        private static readonly Lazy<Dictionary<string, Type>> Types = new Lazy<Dictionary<string, Type>>(LoadTypes);
        // The whole name after each "{", whatever its characters: XML names and prefixes may use far more than ASCII
        // letters ("{é:Static ...}" with é mapped to the XAML namespace), and anything not allowed is refused. A name
        // never starts with a digit, which leaves format items ("{}{0:N0}") alone.
        private static readonly Regex Extension = new Regex(@"\{\s*(?<name>[^\s{}=,\d][^\s{}=,]*)", RegexOptions.CultureInvariant);
        private static readonly Regex UnsafeBindingOption = new Regex(@"(?<![\w.])(Converter|ConverterParameter|ConverterCulture|Source|XPath|AsyncState|BindsDirectlyToSource)\s*=", RegexOptions.CultureInvariant);
        private static readonly Regex LocationText = new Regex(@"^\s*(?:[A-Za-z][A-Za-z0-9+.\-]*:|\\\\|//)|\\", RegexOptions.CultureInvariant);
        private static readonly Regex ContextColorText = new Regex(@"ContextColor", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex OutsideBinding =new Regex(@"AncestorType|FindAncestor", RegexOptions.CultureInvariant);
        // Property paths that climb out of the previewed tree (Parent, VisualParent, LogicalParent, .TemplatedParent).
        private static readonly Regex ParentPath = new Regex(@"(?<![\w])(?:Parent|VisualParent|LogicalParent)(?![\w])|\.TemplatedParent(?![\w])", RegexOptions.CultureInvariant);
        private static readonly Regex RelativeSourceText = new Regex(@"\{RelativeSource[^{}]*\}|RelativeSource\s*[:=]\s*\w+", RegexOptions.CultureInvariant);
        private static readonly Regex ElementNameOption = new Regex(@"(?<![\w.])ElementName\s*=\s*(?<name>[^,{}\s]+)", RegexOptions.CultureInvariant);
        private static readonly Regex TypeExtension = new Regex(@"\{x:Type\s+(?:TypeName\s*=\s*)?(?<type>[^{}\s]+)\s*\}", RegexOptions.CultureInvariant);
        // prefix:Name in a value; like Extension, any character an XML name may contain (not only ASCII letters).
        private static readonly Regex PrefixedName = new Regex(@"(?<![\w.])(?<prefix>[^\s\d{}()\[\]=,:;'""./\\<>-][^\s{}()\[\]=,:;'""/\\<>]*):(?<name>[^\s\d{}()\[\]=,:;'""./\\<>-][^\s{}()\[\]=,:;'""/\\<>]*)", RegexOptions.CultureInvariant);

        private static Dictionary<string, Type> LoadTypes()
        {
            var result = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var assembly in new[] { typeof(FrameworkElement).Assembly, typeof(UIElement).Assembly, typeof(DependencyObject).Assembly })
                foreach (var type in assembly.GetExportedTypes())
                    if (!type.IsGenericTypeDefinition && !type.IsNested && Array.IndexOf(VisualNamespaces, type.Namespace) >= 0 && !DeniedTypes.Contains(type.Name) && !result.ContainsKey(type.Name))
                        result.Add(type.Name, type);
            // From System.Windows.Data only the binding markup itself (data providers stay excluded).
            result["Binding"] = typeof(System.Windows.Data.Binding);
            result["RelativeSource"] = typeof(System.Windows.Data.RelativeSource);
            return result;
        }

        /// <summary>
        /// Empty implicit styles for every allowed WPF element type. Placed above a preview, they stop the host
        /// application's implicit styles (QuickLook's own) from reaching the previewed controls, which then use the
        /// document's styles or the WPF theme, as they would in the application itself.
        /// </summary>
        public static ResourceDictionary IsolationStyles()
        {
            var dictionary = new ResourceDictionary();
            foreach (var type in Types.Value.Values)
                if (!type.IsAbstract && (typeof(FrameworkElement).IsAssignableFrom(type) || typeof(FrameworkContentElement).IsAssignableFrom(type)))
                    dictionary.Add(type, new Style(type));
            return dictionary;
        }

        /// <summary>The allowed WPF type for a presentation-namespace element name, or null.</summary>
        public static Type Resolve(XName name) =>
            name.NamespaceName == P && Types.Value.TryGetValue(name.LocalName, out var type) ? type : null;

        /// <summary>
        /// Sanitizes a document in place (pass a freshly parsed one); <paramref name="appResources"/> (the sibling
        /// App.faml's resources) are merged in.
        /// </summary>
        public static SanitizedXaml Sanitize(XDocument document, XElement appResources = null, Func<int, int, int> lineMap = null)
        {
            if (Depth(document.Root) > MaxDepth) throw new PreviewRejectedException(L($"要素の入れ子が深すぎるため、プレビューしません ({MaxDepth} 段まで)。", $"The elements are nested too deeply to preview (at most {MaxDepth} levels)."));
            var previousMap = _lineMap;
            _lineMap = lineMap;
            try { return SanitizeCore(document, appResources); }
            finally { _lineMap = previousMap; }
        }

        private static int Depth(XElement root)
        {
            int max = 0;
            var stack = new Stack<(XElement, int)>();
            stack.Push((root, 1));
            while (stack.Count > 0)
            {
                var (e, d) = stack.Pop();
                if (d > max) max = d;
                if (max > MaxDepth) break;
                foreach (var child in e.Elements()) stack.Push((child, d + 1));
            }
            return max;
        }

        private static SanitizedXaml SanitizeCore(XDocument document, XElement appResources)
        {
            var result = new SanitizedXaml();
            var root = document.Root;
            result.RootName = root.Name.LocalName;
            result.ClassName = (string)root.Attribute(Xn + "Class");
            result.Width = ParseSize((string)root.Attribute(XName.Get("DesignWidth", D)));
            result.Height = ParseSize((string)root.Attribute(XName.Get("DesignHeight", D)));

            if (root.Name.NamespaceName == P && root.Name.LocalName is string rootName && (rootName == "Window" || rootName == "Page" || rootName == "NavigationWindow"))
                ReplaceWindow(root, result);
            if (root.Name.NamespaceName == P && root.Name.LocalName == "Application")
            {
                // An application is shown through its resources.
                var resources = root.Element(Pn + "Application.Resources");
                var dictionary = new XElement(Pn + "ResourceDictionary");
                if (resources != null)
                {
                    var items = resources.Elements().ToList();
                    if (items.Count == 1 && items[0].Name == Pn + "ResourceDictionary" && items[0].Attribute(Xn + "Key") == null) dictionary = new XElement(items[0]);
                    else dictionary.Add(items.Select(i => new XElement(i)));
                }
                foreach (var a in root.Attributes().Where(a => a.IsNamespaceDeclaration)) dictionary.SetAttributeValue(a.Name, a.Value);
                root.ReplaceWith(dictionary);
                root = dictionary;
                result.RootName = "Application";
            }

            Sanitize(root, result, null);
            if (appResources != null && root.Name.LocalName != "ResourceDictionary") MergeResources(root, appResources, result);
            RemoveUnresolvedStaticResources(root, result);
            RemoveIncomplete(root, result);
            // Only the WPF presentation and XAML namespaces remain: nothing can make XamlReader load an assembly.
            foreach (var declaration in root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Where(a => a.IsNamespaceDeclaration && a.Value != P && a.Value != X).ToList())
                declaration.Remove();
            root.SetAttributeValue("xmlns", P);
            root.SetAttributeValue(XNamespace.Xmlns + "x", X);
            result.Xaml = document.ToString(SaveOptions.DisableFormatting);
            return result;
        }

        /// <summary>Sanitized resources of an Application document (for merging into other previews), or null.</summary>
        public static XElement ApplicationResources(XDocument application, List<string> removed = null, Func<int, int, int> lineMap = null)
        {
            if (application?.Root == null || application.Root.Name != Pn + "Application") return null;
            var sanitized = Sanitize(application, null, lineMap);
            removed?.AddRange(sanitized.Removed);
            var root = FamlDocument.Parse(sanitized.Xaml).Root;
            return root.Name == Pn + "ResourceDictionary" && root.HasElements ? root : null;
        }

        public static object Load(SanitizedXaml sanitized) => XamlReader.Parse(sanitized.Xaml);

        private static void ReplaceWindow(XElement window, SanitizedXaml result)
        {
            string owner = window.Name.LocalName;
            result.WasWindow = true;
            string title = (string)window.Attribute("Title");
            result.Title = title != null && title.TrimStart().StartsWith("{", StringComparison.Ordinal) ? null : title;   // bound titles have no value here
            if (double.IsNaN(result.Width)) result.Width = ParseSize((string)window.Attribute("Width"));
            if (double.IsNaN(result.Height)) result.Height = ParseSize((string)window.Attribute("Height"));
            foreach (var attribute in window.Attributes().ToList())
            {
                if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None) continue;
                attribute.Remove();
                if (WindowCarry.TryGetValue(attribute.Name.LocalName, out var target)) window.SetAttributeValue(target, attribute.Value);
            }
            foreach (var property in window.Elements().Where(e => e.Name.LocalName.Contains(".")).ToList())
            {
                if (property.Name == Pn + owner + ".Resources") property.Name = Pn + "Border.Resources";
                else if (property.Name == Pn + owner + ".Content") property.Name = Pn + "Border.Child";
                else property.Remove();   // InputBindings, DataContext, WindowChrome.WindowChrome, TaskbarItemInfo, Style, ...
            }
            // Reported under its own name (Window, not the Border that stands in for it).
            window.AddAnnotation(new OriginalName(window.GetPrefixOfNamespace(window.Name.Namespace) is string p && p.Length > 0 ? p + ":" + owner : owner));
            window.Name = Pn + "Border";
        }

        private sealed class OriginalName
        {
            public OriginalName(string name) => Name = name;
            public string Name { get; }
        }

        // The attribute as written: x:Class, d:DesignWidth, Grid.Row, ...
        private static string QualifiedName(XElement element, XAttribute attribute)
        {
            if (attribute.Name.Namespace == XNamespace.None) return attribute.Name.LocalName;
            string prefix = element.GetPrefixOfNamespace(attribute.Name.Namespace);
            return string.IsNullOrEmpty(prefix) ? attribute.Name.LocalName : prefix + ":" + attribute.Name.LocalName;
        }

        private static void Sanitize(XElement element, SanitizedXaml result, XElement parent)
        {
            string ns = element.Name.NamespaceName, local = element.Name.LocalName;
            if (ns == D || ns == MC || ns == FamlDocument.FamlDirectives || ns == X)
            {
                result.Removed.Add($"{Describe(element)}: {L("XAML の指令・デザイン時要素", "XAML directive or design-time element")}");
                element.Remove();
                return;
            }
            if (local.Contains("."))
            {
                // Property element: <Owner.Property>, checked like the attribute Owner.Property, including its text.
                var owner = Resolve(XName.Get(local.Substring(0, local.IndexOf('.')), ns));
                if (owner == null) { result.Removed.Add($"{Describe(element)}: {L("プレビュー対象外の型のプロパティ", "property of a type excluded from the preview")}"); element.Remove(); return; }
                string property = local.Substring(local.IndexOf('.') + 1);
                var parentType = parent != null && !parent.Name.LocalName.Contains(".") ? Resolve(parent.Name) : null;
                var target = parentType != null && owner.IsAssignableFrom(parentType) ? parentType : owner;
                Type propertyType = PropertyType(target, property);
                string reason = property == "VisualTree" ? L("テンプレートの要素ファクトリー", "template element factory") : CheckProperty(property, propertyType);
                // Setter.Value / Trigger.Value: the type of the dependency property the setter names.
                if (reason == null && property == "Value" && parent != null && (parentType == typeof(Setter) || parentType == typeof(Trigger) || parentType == typeof(Condition)))
                {
                    reason = CheckSetterProperty(parent, out propertyType);
                }
                string text = TextOf(element);
                if (reason == null && text != null) reason = CheckValue(element, property, propertyType, text, typed: propertyType != null || property != "Value");
                if (reason != null) { result.Removed.Add($"{Describe(element)}: {reason}"); element.Remove(); return; }
                foreach (var child in element.Elements().ToList()) Sanitize(child, result, element);
                return;
            }
            var type = Resolve(element.Name);
            if (type == null)
            {
                Unknown(element, result, parent);
                return;
            }
            bool hadTargetType = element.Attribute("TargetType") != null, hadDataType = element.Attribute("DataType") != null;
            foreach (var attribute in element.Attributes().ToList())
            {
                if (attribute.IsNamespaceDeclaration) continue;
                string reason = CheckAttribute(element, type, attribute);
                if (reason == null) continue;
                result.Removed.Add(L($"{Describe(element)} の {QualifiedName(element, attribute)}: {reason}", $"{QualifiedName(element, attribute)} of {Describe(element)}: {reason}"));
                attribute.Remove();
            }
            // Text content: the content property's value, or initialization text converted by the type's converter
            // (<FontFamily>file:///font.ttf#Name</FontFamily>).
            string content = TextOf(element);
            if (content != null)
            {
                string contentProperty = type.GetCustomAttributes(typeof(ContentPropertyAttribute), true).OfType<ContentPropertyAttribute>().FirstOrDefault()?.Name;
                Type contentType = contentProperty != null ? PropertyType(type, contentProperty) : type;
                bool textual = contentType == typeof(string) || contentType == typeof(object) || contentType != null && typeof(System.Collections.IList).IsAssignableFrom(contentType);
                string reason = textual ? null : CheckProperty(contentProperty ?? type.Name, contentType) ?? CheckValue(element, contentProperty ?? type.Name, contentType, content, typed: true);
                if (reason != null)
                {
                    result.Removed.Add(L($"{Describe(element)} のテキスト内容: {reason}", $"Text content of {Describe(element)}: {reason}"));
                    foreach (var node in element.Nodes().Where(n => n is XText).ToList()) node.Remove();
                }
            }
            // <RelativeSource> without a mode searches ancestors (its default is FindAncestor).
            if (type == typeof(System.Windows.Data.RelativeSource) && !(((string)element.Attribute("Mode"))?.Trim() is string mode && (mode == "Self" || mode == "TemplatedParent" || mode == "PreviousData")))
            {
                result.Removed.Add($"{Describe(element)}: {L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview")}");
                element.Remove();
                return;
            }
            // A style or template whose target type was removed cannot resolve its setters and template bindings.
            if ((type == typeof(Style) || typeof(FrameworkTemplate).IsAssignableFrom(type)) && hadTargetType && element.Attribute("TargetType") == null
                || typeof(DataTemplate).IsAssignableFrom(type) && hadDataType && element.Attribute("DataType") == null && element.Attribute(Xn + "Key") == null)
            {
                result.Removed.Add($"{Describe(element)}: {L("対象の型を除外したため削除", "removed because its target type was excluded")}");
                element.Remove();
                return;
            }
            // A setter or trigger whose property was removed cannot be loaded.
            if ((type == typeof(Setter) || type == typeof(Trigger)) && element.Attribute("Property") == null)
            {
                result.Removed.Add($"{Describe(element)}: {L("対象プロパティを除外したため削除", "removed because its target property was excluded")}");
                element.Remove();
                return;
            }
            foreach (var child in element.Elements().ToList()) Sanitize(child, result, element);
            if (type == typeof(Setter) && element.Attribute("Value") == null && !element.Elements().Any())
            {
                result.Removed.Add($"{Describe(element)}: {L("値を除外したため削除", "removed because its value was excluded")}");
                element.Remove();
            }
        }

        private static string CheckAttribute(XElement element, Type type, XAttribute attribute)
        {
            var name = attribute.Name;
            if (name.NamespaceName == X)
                return !KeptDirectives.Contains(name.LocalName) ? L("コードに関わる XAML 指令", "XAML directive involving code")
                    : name.LocalName == "Key" ? CheckValue(element, "Key", typeof(object), attribute.Value, typed: true) : null;
            if (name.Namespace != XNamespace.None) return name.NamespaceName == D || name.NamespaceName == MC || name.NamespaceName == FamlDocument.FamlDirectives ? L("デザイン時・FAML の指令", "design-time or FAML directive") : L("プレビュー対象外の添付プロパティ", "attached property excluded from the preview");
            string local = name.LocalName, value = attribute.Value;
            Type owner = type;
            string property = local;
            if (local.Contains("."))
            {
                owner = Resolve(Pn + local.Substring(0, local.IndexOf('.')));
                property = local.Substring(local.IndexOf('.') + 1);
                if (owner == null) return L("プレビュー対象外の添付プロパティ", "attached property excluded from the preview");
            }
            if (IsEvent(owner, property, attached: owner != type || local.Contains("."))) return L("イベント ハンドラー", "event handler");
            Type propertyType = PropertyType(owner, property);
            string reason = CheckProperty(property, propertyType);
            if (reason != null) return reason;
            bool setterLike = type == typeof(Setter) || type == typeof(Trigger) || type == typeof(Condition);
            if (setterLike && property == "Property")
            {
                // The property a setter sets: never a location, popup or binding plumbing property.
                string prop = value.Trim();
                string bare = prop.Substring(prop.LastIndexOf('.') + 1);
                if (LocationProperties.Contains(bare) || DeniedProperties.Contains(bare)) return L("外部の参照・ポップアップなどの設定", "external reference, popup or similar setting");
                if (ForeignPrefix(element, prop)) return L("プレビュー対象外の型の参照", "reference to a type excluded from the preview");
                return null;
            }
            if (setterLike && property == "Value")
            {
                // The value is converted with the type of the dependency property the setter names.
                reason = CheckSetterProperty(element, out var setterType);
                return reason ?? CheckValue(element, property, setterType, value, typed: setterType != null);
            }
            if (type == typeof(System.Windows.Data.RelativeSource) && property == "Mode" && value.Trim() == "FindAncestor") return L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview");
            if (type == typeof(System.Windows.Data.Binding) && property == "Path" && ParentPath.IsMatch(value)) return L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview");
            if (type == typeof(System.Windows.Data.Binding) && property == "ElementName" && !NameDefined(element, value.Trim())) return L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview");
            if (property == "TargetType" || property == "DataType")
            {
                string trimmedType = value.Trim();
                if (trimmedType.StartsWith("{", StringComparison.Ordinal) && !trimmedType.StartsWith("{x:Type", StringComparison.Ordinal)) return CheckValue(element, property, propertyType, value, typed: true);
                return TypeAllowed(element, trimmedType) ? null : L("プレビュー対象外の型の参照", "reference to a type excluded from the preview");
            }
            return CheckValue(element, property, propertyType, value, typed: propertyType != null);
        }

        // A property that is never kept, by name or by type (whatever its value).
        private static string CheckProperty(string property, Type propertyType)
        {
            if (LocationProperties.Contains(property)) return L("外部のファイル・URL の参照", "reference to an external file or URL");
            if (DeniedProperties.Contains(property))
                return property.StartsWith("Is", StringComparison.Ordinal) ? L("ポップアップを開く設定", "setting that opens a popup") : property == "AncestorType" ? L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview") : L("Binding の Converter など", "Binding Converter or similar");
            if (propertyType != null && (propertyType == typeof(Uri) || typeof(System.Windows.Media.ImageSource).IsAssignableFrom(propertyType)
                || typeof(System.Windows.Media.Effects.PixelShader).IsAssignableFrom(propertyType)))
                return L("外部のファイル・URL の参照", "reference to an external file or URL");
            return null;
        }

        // A value: markup extensions are restricted; literals are checked for the conversions that load files.
        // typed: the property type is known (otherwise any location-like text is refused).
        private static string CheckValue(XElement element, string property, Type propertyType, string value, bool typed)
        {
            string trimmed = value.Trim();
            // Colors (and brushes, setter values, binding fallbacks converted to them) may name an ICC profile file or URL:
            // "ContextColor \\server\share\p.icc 1,0,0,0" loads it. Only text that stays text (string and object properties)
            // is kept; any other or unknown type may convert it to a color.
            bool staysText = typed && (propertyType == typeof(string) || propertyType == typeof(object));
            if (!staysText && ContextColorText.IsMatch(trimmed)) return L("外部の色プロファイルの参照 (ContextColor)", "reference to an external color profile (ContextColor)");
            if (trimmed.StartsWith("{", StringComparison.Ordinal) && !trimmed.StartsWith("{}", StringComparison.Ordinal))
            {
                foreach (Match m in Extension.Matches(trimmed))
                    if (!AllowedExtensions.Contains(m.Groups["name"].Value)) return L($"許可していないマークアップ拡張 ({m.Groups["name"].Value})", $"markup extension not allowed ({m.Groups["name"].Value})");
                if (UnsafeBindingOption.IsMatch(trimmed)) return L("Binding の Source / Converter など", "Binding Source, Converter or similar");
                if (OutsideBinding.IsMatch(trimmed) || ParentPath.IsMatch(RelativeSourceText.Replace(trimmed, ""))) return L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview");
                foreach (Match m in ElementNameOption.Matches(trimmed))
                    if (!NameDefined(element, m.Groups["name"].Value)) return L("プレビューの外の要素を参照する Binding", "Binding that refers to elements outside the preview");
                foreach (Match m in TypeExtension.Matches(trimmed))
                    if (!TypeAllowed(element, m.Groups["type"].Value)) return L("プレビュー対象外の型の参照", "reference to a type excluded from the preview");
                if (ForeignPrefix(element, trimmed)) return L("プレビュー対象外の型の参照", "reference to a type excluded from the preview");
                return null;
            }
            if (!typed || propertyType == null)
                return LocationText.IsMatch(trimmed) ? L("外部のファイル・URL の参照", "reference to an external file or URL") : null;
            if (propertyType == typeof(Uri) || typeof(System.Windows.Media.ImageSource).IsAssignableFrom(propertyType))
                return L("外部のファイル・URL の参照", "reference to an external file or URL");
            // Font families may name font files ("file:///x.ttf#Name", "\\server\share\#Name"); cursors may name .cur files.
            if (propertyType == typeof(System.Windows.Media.FontFamily) && (LocationText.IsMatch(trimmed) || trimmed.IndexOfAny(new[] { '/', '#' }) >= 0))
                return L("外部のフォント ファイルの参照", "reference to an external font file");
            if (propertyType == typeof(System.Windows.Input.Cursor) && !Regex.IsMatch(trimmed, "^[A-Za-z]+$"))
                return L("外部のカーソル ファイルの参照", "reference to an external cursor file");
            if (propertyType == typeof(Type) && !TypeAllowed(element, trimmed)) return L("プレビュー対象外の型の参照", "reference to a type excluded from the preview");
            return null;
        }

        // The dependency property a Setter / Trigger / Condition names, resolved against the style or template target
        // (or the TargetName element): its type, or null when it cannot be resolved.
        private static string CheckSetterProperty(XElement setter, out Type propertyType)
        {
            propertyType = null;
            string prop = ((string)setter.Attribute("Property"))?.Trim();
            if (string.IsNullOrEmpty(prop)) return null;
            string bare = prop.Substring(prop.LastIndexOf('.') + 1);
            if (LocationProperties.Contains(bare) || DeniedProperties.Contains(bare)) return L("外部の参照・ポップアップなどの設定", "external reference, popup or similar setting");
            Type owner = null;
            int dot = prop.LastIndexOf('.');
            if (dot > 0) owner = ResolveTypeName(setter, prop.Substring(0, dot));
            else
            {
                string targetName = (string)setter.Attribute("TargetName");
                if (targetName != null)
                {
                    var template = setter.Ancestors().FirstOrDefault(a => a.Name.LocalName.EndsWith("Template", StringComparison.Ordinal));
                    var named = template?.Descendants().FirstOrDefault(d => ((string)d.Attribute(Xn + "Name") ?? (string)d.Attribute("Name")) == targetName);
                    if (named != null) owner = Resolve(named.Name);
                }
                if (owner == null)
                {
                    var styled = setter.Ancestors().FirstOrDefault(a => a.Attribute("TargetType") != null);
                    if (styled != null) owner = ResolveTypeName(styled, (string)styled.Attribute("TargetType"));
                }
            }
            if (owner != null) propertyType = PropertyType(owner, bare);
            return propertyType != null ? CheckProperty(bare, propertyType) : null;
        }

        // A type named in markup ("Button", "p:Button", "{x:Type Button}"): only the allowed WPF types.
        private static bool TypeAllowed(XElement context, string text) => ResolveTypeName(context, text) != null;

        private static Type ResolveTypeName(XElement context, string text)
        {
            if (text == null) return null;
            text = text.Trim();
            var m = Regex.Match(text, @"^\{x:Type\s+(?:TypeName\s*=\s*)?(?<t>[^{}\s]+)\s*\}$");
            if (m.Success) text = m.Groups["t"].Value;
            int colon = text.IndexOf(':');
            XNamespace ns = colon > 0 ? context.GetNamespaceOfPrefix(text.Substring(0, colon)) : context.GetDefaultNamespace();
            string local = colon > 0 ? text.Substring(colon + 1) : text;
            if (ns == null || ns.NamespaceName != P || !Regex.IsMatch(local, @"^[A-Za-z_]\w*$")) return null;
            return Resolve(ns + local);
        }

        // ElementName resolves through the host's name scopes when the document does not define the name.
        private static bool NameDefined(XElement context, string name) =>
            context.Document?.Root?.DescendantsAndSelf().Any(e => ((string)e.Attribute(Xn + "Name") ?? (string)e.Attribute("Name")) == name) == true;

        // Non-whitespace text directly inside an element, or null.
        private static string TextOf(XElement element)
        {
            var text = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value));
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        // Setters, triggers and conditions left without their property or value cannot be loaded.
        private static void RemoveIncomplete(XElement root, SanitizedXaml result)
        {
            foreach (var element in root.DescendantsAndSelf().Where(e => e.Name.NamespaceName == P && (e.Name.LocalName == "Setter" || e.Name.LocalName == "Trigger" || e.Name.LocalName == "Condition")).ToList())
            {
                if (element.Parent == null) continue;
                // A Setter needs a value; a trigger or condition without one compares with null.
                var valueElement = element.Element(Pn + element.Name.LocalName + ".Value");
                bool hasValue = element.Attribute("Value") != null || valueElement != null && (valueElement.HasElements || TextOf(valueElement) != null);
                if (valueElement != null && !hasValue) valueElement.Remove();
                bool hasTarget = element.Attribute("Property") != null || element.Name.LocalName == "Condition" && element.Attribute("Binding") != null;
                if (hasTarget && (hasValue || element.Name.LocalName != "Setter")) continue;
                result.Removed.Add($"{Describe(element)}: {L("対象プロパティまたは値を除外したため削除", "removed because its target property or value was excluded")}");
                element.Remove();
            }
        }

        private static bool ForeignPrefix(XElement element, string value)
        {
            foreach (Match m in PrefixedName.Matches(value))
            {
                string prefix = m.Groups["prefix"].Value;
                if (prefix == "x") continue;
                var ns = element.GetNamespaceOfPrefix(prefix);
                if (ns == null || ns.NamespaceName != P) return true;
                if (Resolve(ns + m.Groups["name"].Value.Split('.')[0]) == null) return true;
            }
            return false;
        }

        private static bool IsEvent(Type owner, string name, bool attached)
        {
            if (owner.GetEvent(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static) != null) return true;
            var field = owner.GetField(name + "Event", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            return field != null && field.FieldType == typeof(RoutedEvent);
        }

        private static Type PropertyType(Type owner, string name)
        {
            var property = owner.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => p.Name == name);
            if (property != null) return property.PropertyType;
            var getter = owner.GetMethod("Get" + name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            return getter?.ReturnType;
        }

        // A custom or excluded element: a labelled placeholder where an element can stand, otherwise removed.
        private static void Unknown(XElement element, SanitizedXaml result, XElement parent)
        {
            string label = Describe(element);
            bool resourceSlot = parent == null || parent.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal) || parent.Name.LocalName == "ResourceDictionary"
                || parent.Name.LocalName.EndsWith(".MergedDictionaries", StringComparison.Ordinal);
            // An element can stand where the parent holds visuals: a panel, decorator, content or items control, text
            // inlines, or one of their content property elements (not a Style, trigger, storyboard, geometry, ...).
            var parentType = parent != null && !parent.Name.LocalName.Contains(".") ? Resolve(parent.Name) : null;
            bool visualSlot = !resourceSlot && (parentType != null
                ? typeof(System.Windows.Controls.Panel).IsAssignableFrom(parentType) || typeof(System.Windows.Controls.Decorator).IsAssignableFrom(parentType)
                  || typeof(System.Windows.Controls.ContentControl).IsAssignableFrom(parentType) || typeof(System.Windows.Controls.ItemsControl).IsAssignableFrom(parentType)
                  || typeof(System.Windows.Controls.TextBlock).IsAssignableFrom(parentType) || typeof(System.Windows.Controls.Primitives.Popup).IsAssignableFrom(parentType)
                : parent != null && Regex.IsMatch(parent.Name.LocalName, @"\.(Content|Child|Children|Items|Header|ToolTip|Inlines)$"));
            if (!visualSlot || element.Name.NamespaceName == P && DeniedTypes.Contains(element.Name.LocalName))
            {
                result.Removed.Add($"{label}: {L("プレビュー対象外の型", "type excluded from the preview")}");
                element.Remove();
                return;
            }
            result.Removed.Add($"{label}: {L("プレビュー対象外の型 (プレースホルダーで表示)", "type excluded from the preview (shown as a placeholder)")}");
            var placeholder = new XElement(Pn + "Border",
                new XAttribute("BorderBrush", "#99808080"), new XAttribute("BorderThickness", "1"), new XAttribute("Background", "#14808080"),
                new XAttribute("MinHeight", "22"), new XAttribute("Padding", "6,2"),
                new XElement(Pn + "TextBlock", new XAttribute("Text", label), new XAttribute("Foreground", "#FF808080"), new XAttribute("FontSize", "11"),
                    new XAttribute("VerticalAlignment", "Center"), new XAttribute("TextTrimming", "CharacterEllipsis")));
            foreach (var attribute in element.Attributes().Where(a => a.Name.Namespace == XNamespace.None))
            {
                string n = attribute.Name.LocalName;
                bool layout = n is "Width" || n is "Height" || n is "MinWidth" || n is "MinHeight" || n is "MaxWidth" || n is "MaxHeight" || n is "Margin"
                    || n is "HorizontalAlignment" || n is "VerticalAlignment" || n is "Grid.Row" || n is "Grid.Column" || n is "Grid.RowSpan"
                    || n is "Grid.ColumnSpan" || n is "DockPanel.Dock" || n is "Canvas.Left" || n is "Canvas.Top" || n is "Panel.ZIndex";
                if (layout && !attribute.Value.TrimStart().StartsWith("{", StringComparison.Ordinal)) placeholder.SetAttributeValue(n, attribute.Value);
            }
            element.ReplaceWith(placeholder);
        }

        private static void MergeResources(XElement root, XElement appResources, SanitizedXaml result)
        {
            string owner = root.Name.LocalName;
            var resources = root.Element(Pn + owner + ".Resources");
            XElement dictionary;
            if (resources == null)
            {
                resources = new XElement(Pn + owner + ".Resources");
                root.AddFirst(resources);
                dictionary = new XElement(Pn + "ResourceDictionary");
                resources.Add(dictionary);
            }
            else
            {
                var items = resources.Elements().ToList();
                if (items.Count == 1 && items[0].Name == Pn + "ResourceDictionary" && items[0].Attribute(Xn + "Key") == null) dictionary = items[0];
                else
                {
                    dictionary = new XElement(Pn + "ResourceDictionary", items.Select(i => new XElement(i)));
                    resources.RemoveNodes();
                    resources.Add(dictionary);
                }
                resources.Remove();
                root.AddFirst(resources);
            }
            var merged = dictionary.Element(Pn + "ResourceDictionary.MergedDictionaries");
            if (merged == null) { merged = new XElement(Pn + "ResourceDictionary.MergedDictionaries"); dictionary.AddFirst(merged); }
            merged.AddFirst(new XElement(Pn + "ResourceDictionary", appResources.Nodes()));
        }

        // A StaticResource whose key is defined nowhere in the preview would make loading fail: drop the attribute.
        private static void RemoveUnresolvedStaticResources(XElement root, SanitizedXaml result)
        {
            var keys = new HashSet<string>(root.DescendantsAndSelf().Select(e => (string)e.Attribute(Xn + "Key")).Where(k => k != null), StringComparer.Ordinal);
            foreach (var element in root.DescendantsAndSelf().ToList())
                foreach (var attribute in element.Attributes().ToList())
                {
                    var m = Regex.Match(attribute.Value.Trim(), @"^\{StaticResource\s+(?:ResourceKey\s*=\s*)?(?<key>[^{}\s]+)\s*\}$");
                    if (!m.Success || keys.Contains(m.Groups["key"].Value)) continue;
                    result.Removed.Add(L($"{Describe(element)} の {QualifiedName(element, attribute)}: リソース '{m.Groups["key"].Value}' が見つからない", $"{QualifiedName(element, attribute)} of {Describe(element)}: resource '{m.Groups["key"].Value}' not found"));
                    attribute.Remove();
                }
        }

        private static string Describe(XElement element)
        {
            string prefix = element.GetPrefixOfNamespace(element.Name.Namespace);
            string name = element.Annotation<OriginalName>()?.Name ?? (string.IsNullOrEmpty(prefix) ? element.Name.LocalName : prefix + ":" + element.Name.LocalName);
            var info = (System.Xml.IXmlLineInfo)element;
            int line = info.HasLineInfo() ? info.LineNumber : 0;
            if (line > 0 && _lineMap != null) line = _lineMap(line, info.LinePosition);   // the FAML line (the XAML may have fewer)
            return line > 0 ? L($"{name} ({line} 行)", $"{name} (line {line})") : name;
        }

        private static double ParseSize(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0 && d < 10000 ? d : double.NaN;
    }
}
