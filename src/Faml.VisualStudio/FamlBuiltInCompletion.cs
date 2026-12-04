using System;
using System.Collections.Generic;
using System.Linq;

namespace Faml.VisualStudio
{
    internal enum FamlCompletionKind { None, Element, Attribute, EndTag }

    /// <summary>
    /// WPF completion for FAML from <see cref="FamlTypeCatalog"/> (the project's reference assemblies): element names
    /// after <c>&lt;</c>, including the property elements of the parent element (<c>ResourceDictionary.MergedDictionaries</c>)
    /// and of an owner typed with a dot (<c>Grid.</c>); properties, events, attached properties and directives in a start
    /// tag; and the innermost open element after <c>&lt;/</c>.
    /// </summary>
    internal static class FamlBuiltInCompletion
    {
        private static readonly string[] Directives = { "x:Name", "x:Key", "x:Class", "x:Uid", "x:FieldModifier", "x:Shared", "faml:Defer", "faml:Async" };

        public static IReadOnlyCollection<string> ElementNames => FamlTypeCatalog.Default.ElementNames(FamlTypeCatalog.Presentation);

        /// <summary>Classifies the position in FAML text: element name after <c>&lt;</c>, attribute name inside a start tag, end tag name after <c>&lt;/</c>, or none.</summary>
        public static FamlCompletionKind Classify(string text, int position, out string elementName) => Classify(text, position, out elementName, out _);

        /// <summary>As <see cref="Classify(string, int, out string)"/>; <paramref name="parentName"/> is the innermost open element.</summary>
        public static FamlCompletionKind Classify(string text, int position, out string elementName, out string parentName)
        {
            var context = FamlMarkup.Analyze(text, position);
            parentName = context.Parent?.Name;
            elementName = null;
            switch (context.Kind)
            {
                case FamlMarkupKind.ElementName:
                    return FamlCompletionKind.Element;
                case FamlMarkupKind.AttributeName:
                    elementName = context.TagName;
                    return FamlCompletionKind.Attribute;
                case FamlMarkupKind.EndTagName:
                    elementName = parentName;
                    return parentName == null ? FamlCompletionKind.None : FamlCompletionKind.EndTag;
                default:
                    return FamlCompletionKind.None;
            }
        }

        /// <summary>Items with the WPF presentation namespace as the default namespace (no project context).</summary>
        public static IEnumerable<string> Items(FamlCompletionKind kind, string elementName) =>
            Items(kind, elementName, null, null, FamlTypeCatalog.Default, null);

        /// <param name="parentName">The innermost open element (for its property elements).</param>
        /// <param name="typed">The name typed so far (an owner followed by a dot lists that owner's property elements).</param>
        /// <param name="namespaces">The document's XML namespace prefixes ("" = default namespace); null: the WPF namespace only.</param>
        public static IEnumerable<string> Items(FamlCompletionKind kind, string elementName, string parentName, string typed, FamlTypeCatalog catalog, IReadOnlyDictionary<string, string> namespaces)
        {
            namespaces = namespaces ?? new Dictionary<string, string> { [""] = FamlTypeCatalog.Presentation };
            switch (kind)
            {
                case FamlCompletionKind.EndTag:
                    return elementName == null ? Enumerable.Empty<string>() : new[] { elementName };
                case FamlCompletionKind.Element:
                {
                    var items = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var pair in namespaces)
                    {
                        if (!catalog.CanResolve(pair.Value)) continue;
                        string prefix = pair.Key.Length == 0 ? "" : pair.Key + ":";
                        foreach (var name in catalog.ElementNames(pair.Value)) items.Add(prefix + name);
                    }
                    // Property elements of the parent (<ResourceDictionary.MergedDictionaries>) and of a typed owner (<Grid.).
                    foreach (var owner in new[] { parentName, typed != null && typed.IndexOf('.') > 0 ? typed.Substring(0, typed.IndexOf('.')) : null })
                    {
                        if (owner == null || owner.IndexOf('.') >= 0) continue;
                        var type = ResolveName(owner, catalog, namespaces);
                        if (type != null) foreach (var property in catalog.PropertyElements(type)) items.Add(owner + "." + property);
                    }
                    return items.OrderBy(n => n, StringComparer.Ordinal);
                }
                case FamlCompletionKind.Attribute:
                {
                    var items = new HashSet<string>(Directives, StringComparer.Ordinal);
                    var type = elementName == null || elementName.IndexOf('.') >= 0 ? null : ResolveName(elementName, catalog, namespaces);
                    if (type != null) foreach (var member in catalog.Members(type)) items.Add(member);
                    if (namespaces.TryGetValue("", out var defaultNamespace) && catalog.CanResolve(defaultNamespace))
                        foreach (var attached in catalog.AttachedNames(defaultNamespace)) items.Add(attached);
                    return items.OrderBy(n => n, StringComparer.Ordinal);
                }
                default:
                    return Enumerable.Empty<string>();
            }
        }

        // "Button" (default namespace) or "ui:NavigationView" (prefixed).
        private static Type ResolveName(string name, FamlTypeCatalog catalog, IReadOnlyDictionary<string, string> namespaces)
        {
            int colon = name.IndexOf(':');
            string prefix = colon < 0 ? "" : name.Substring(0, colon), local = colon < 0 ? name : name.Substring(colon + 1);
            return namespaces.TryGetValue(prefix, out var ns) ? catalog.Resolve(ns, local) : null;
        }
    }
}
