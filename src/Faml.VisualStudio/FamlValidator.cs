using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using static FamlText;

namespace Faml.VisualStudio
{
    /// <summary>A problem found in the converted XAML: 1-based line and column of the name, its length, and the message.</summary>
    internal readonly struct FamlDiagnostic
    {
        public FamlDiagnostic(int line, int column, int length, string message) { Line = line; Column = column; Length = length; Message = message; }
        public int Line { get; }
        public int Column { get; }
        public int Length { get; }
        public string Message { get; }
    }

    /// <summary>
    /// Checks names while typing, as the FAML compiler does at build time: element types, attributes (properties and
    /// events), attached properties and property elements (<c>&lt;ResourceDictionary.MergedDictionaries&gt;</c>) against
    /// <see cref="FamlTypeCatalog"/>. Only what can be resolved is checked: types of the project itself
    /// (clr-namespace without an assembly), unknown XML namespaces and ignorable content are left to the build.
    /// </summary>
    internal static class FamlValidator
    {
        private const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
        private const string MC = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        private const string D = "http://schemas.microsoft.com/expression/blend/2008";
        private static readonly HashSet<string> Directives = new HashSet<string>(StringComparer.Ordinal)
        {
            "Name", "Key", "Class", "ClassModifier", "FieldModifier", "Shared", "Subclass", "TypeArguments", "Uid", "Arguments", "FactoryMethod",
        };

        public static List<FamlDiagnostic> Validate(string xaml, FamlTypeCatalog catalog)
        {
            var diagnostics = new List<FamlDiagnostic>();
            XDocument document;
            try
            {
                using (var reader = XmlReader.Create(new StringReader(xaml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    document = XDocument.Load(reader, LoadOptions.SetLineInfo);
            }
            catch (XmlException) { return diagnostics; }   // reported as a syntax error
            if (document.Root == null || catalog == null) return diagnostics;
            var ignorable = new HashSet<string>(StringComparer.Ordinal) { MC, D, "urn:faml" };
            foreach (var e in document.Root.DescendantsAndSelf())
            {
                var list = (string)e.Attribute(XName.Get("Ignorable", MC));
                if (list == null) continue;
                foreach (var prefix in list.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                    if (e.GetNamespaceOfPrefix(prefix) is XNamespace ns) ignorable.Add(ns.NamespaceName);
            }
            Visit(document.Root, catalog, ignorable, diagnostics);
            return diagnostics;
        }

        private static void Visit(XElement element, FamlTypeCatalog catalog, HashSet<string> ignorable, List<FamlDiagnostic> diagnostics)
        {
            string ns = element.Name.NamespaceName, local = element.Name.LocalName;
            if (ns == X || ignorable.Contains(ns)) return;   // x:Code, x:XData, design-time content
            bool resolvable = catalog.CanResolve(ns);
            if (local.IndexOf('.') >= 0)
            {
                // Property element <Owner.Property>.
                int dot = local.IndexOf('.');
                string ownerName = local.Substring(0, dot), property = local.Substring(dot + 1);
                if (resolvable)
                {
                    var owner = catalog.Resolve(ns, ownerName);
                    if (owner == null) Report(diagnostics, element, QualifiedName(element), L($"不明な型 '{ownerName}'{InNamespace(ns)} です。", $"Unknown type '{ownerName}'{InNamespace(ns)}."));
                    else if (catalog.HasAttachable(owner, property) == false) Report(diagnostics, element, QualifiedName(element), L($"'{owner.Name}' にプロパティ '{property}' がありません。", $"'{owner.Name}' has no property '{property}'."));
                }
                foreach (var child in element.Elements()) Visit(child, catalog, ignorable, diagnostics);
                return;
            }
            Type type = null;
            if (resolvable)
            {
                type = catalog.Resolve(ns, local);
                if (type == null) Report(diagnostics, element, QualifiedName(element), L($"不明な型 '{local}'{InNamespace(ns)} です。", $"Unknown type '{local}'{InNamespace(ns)}."));
            }
            bool generic = element.Attribute(XName.Get("TypeArguments", X)) != null;
            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;
                string ans = attribute.Name.NamespaceName, name = attribute.Name.LocalName;
                if (ans == X)
                {
                    if (!Directives.Contains(name)) Report(diagnostics, attribute, Qualified(element, attribute), L($"不明な XAML ディレクティブ 'x:{name}' です。", $"Unknown XAML directive 'x:{name}'."));
                    continue;
                }
                if (ans == XNamespace.Xml.NamespaceName || ignorable.Contains(ans)) continue;
                int dot = name.IndexOf('.');
                if (dot > 0)
                {
                    // Attached property or event: Owner.Name, the owner in the attribute's namespace (or the element's default).
                    string ownerNs = ans.Length > 0 ? ans : element.GetDefaultNamespace().NamespaceName;
                    if (!catalog.CanResolve(ownerNs)) continue;
                    string ownerName = name.Substring(0, dot), member = name.Substring(dot + 1);
                    var owner = catalog.Resolve(ownerNs, ownerName);
                    if (owner == null) Report(diagnostics, attribute, Qualified(element, attribute), L($"不明な型 '{ownerName}'{InNamespace(ownerNs)} です。", $"Unknown type '{ownerName}'{InNamespace(ownerNs)}."));
                    else if (catalog.HasAttachable(owner, member) == false) Report(diagnostics, attribute, Qualified(element, attribute), L($"'{owner.Name}' に添付プロパティまたは添付イベント '{member}' がありません。", $"'{owner.Name}' has no attachable property or event '{member}'."));
                    continue;
                }
                if (ans.Length > 0 || type == null || generic) continue;
                if (catalog.HasMember(type, name) == false) Report(diagnostics, attribute, Qualified(element, attribute), L($"'{type.Name}' にプロパティまたはイベント '{name}' がありません。", $"'{type.Name}' has no property or event '{name}'."));
            }
            foreach (var child in element.Elements()) Visit(child, catalog, ignorable, diagnostics);
        }

        private static string InNamespace(string ns) => ns == FamlTypeCatalog.Presentation ? "" : L($" (XML 名前空間 '{ns}')", $" in XML namespace '{ns}'");

        private static string QualifiedName(XElement element)
        {
            string prefix = element.GetPrefixOfNamespace(element.Name.Namespace);
            return string.IsNullOrEmpty(prefix) ? element.Name.LocalName : prefix + ":" + element.Name.LocalName;
        }

        private static string Qualified(XElement element, XAttribute attribute)
        {
            if (attribute.Name.Namespace == XNamespace.None) return attribute.Name.LocalName;
            string prefix = element.GetPrefixOfNamespace(attribute.Name.Namespace);
            return string.IsNullOrEmpty(prefix) ? attribute.Name.LocalName : prefix + ":" + attribute.Name.LocalName;
        }

        private static void Report(List<FamlDiagnostic> diagnostics, XObject at, string written, string message)
        {
            var info = (IXmlLineInfo)at;
            if (info.HasLineInfo()) diagnostics.Add(new FamlDiagnostic(info.LineNumber, info.LinePosition, written.Length, message));
        }
    }
}
