// Type information the WPF backend compiles against. The command-line compiler reads the project's reference
// assemblies with reflection (System.Reflection.MetadataLoadContext: metadata only, nothing is loaded for execution);
// the source generator reads the same information from the Roslyn compilation. Both describe the types with this
// model, and the compiler derives everything from it (XML namespaces, properties, events, content properties,
// collections, type converters), so any WPF or third-party type is supported without per-type tables. The generated
// C# never uses reflection: every lookup happens here, at build time.
abstract class FamlTypeSystem
{
    // A public (or, for the compiled assembly itself, internal) type by CLR full name ("System.Windows.Controls.Grid";
    // nested types "Outer.Inner"), or null.
    public abstract FamlType? Find(string fullName);
    // [XmlnsDefinition] of every referenced assembly, in reference order: (XML namespace, CLR namespace, assembly name).
    public abstract IReadOnlyList<(string Xmlns, string ClrNamespace, string Assembly)> XmlnsDefinitions { get; }
    // A type by CLR namespace and name, optionally restricted to an assembly (clr-namespace:X;assembly=Y).
    public virtual FamlType? Find(string clrNamespace, string name, string? assembly)
    {
        var type = Find(clrNamespace.Length == 0 ? name : clrNamespace + "." + name);
        return type != null && (assembly == null || string.Equals(type.Assembly, assembly, StringComparison.OrdinalIgnoreCase)) ? type : null;
    }

    readonly Dictionary<string, List<(string Clr, string Assembly)>> xmlnsMap = new(StringComparer.Ordinal);
    // CLR namespaces (with their assemblies) mapped to an XML namespace, in declaration order.
    public IReadOnlyList<(string Clr, string Assembly)> ClrNamespaces(string xmlns)
    {
        if (!xmlnsMap.TryGetValue(xmlns, out var list))
        {
            list = [];
            foreach (var (x, clr, assembly) in XmlnsDefinitions) if (x == xmlns && !list.Contains((clr, assembly))) list.Add((clr, assembly));
            xmlnsMap[xmlns] = list;
        }
        return list;
    }
    // A type of an XML namespace mapped by [XmlnsDefinition] (the WPF presentation namespace, or a control library's URI).
    public FamlType? FindInXmlns(string xmlns, string name)
    {
        foreach (var (clr, assembly) in ClrNamespaces(xmlns))
            if (Find(clr, name, assembly) is { } type) return type;
        return null;
    }
}

abstract class FamlType
{
    public abstract string FullName { get; }        // CLR name with '.' between nesting levels, without generic arity
    public abstract string Name { get; }
    public abstract string Assembly { get; }
    public abstract FamlType? BaseType { get; }
    public abstract IEnumerable<FamlType> Interfaces { get; }   // all implemented interfaces
    public abstract IReadOnlyList<FamlType> GenericArguments { get; }
    public abstract string MetadataName { get; }    // "Nullable`1", "ICollection`1": identifies generic definitions
    public abstract bool IsEnum { get; }
    public abstract bool IsFlags { get; }
    public abstract string? EnumUnderlyingType { get; }   // full name of an enum's underlying integer type
    public abstract bool IsValueType { get; }
    public abstract bool IsAbstract { get; }
    public abstract bool IsInterface { get; }
    public abstract bool HasPublicDefaultConstructor { get; }
    public abstract IReadOnlyList<string> EnumNames { get; }
    public abstract string? DeclaredContentProperty { get; }   // [ContentProperty] declared on this type
    public abstract string? DeclaredConverter { get; }         // [TypeConverter] declared on this type (full name)
    public abstract string? DeclaredRuntimeNameProperty { get; } // [RuntimeNameProperty] declared on this type
    public abstract FamlProperty? DeclaredProperty(string name);
    public abstract FamlEvent? DeclaredEvent(string name);
    public abstract FamlType? DeclaredStaticField(string name);            // public static field: its type
    public abstract FamlType? DeclaredStaticProperty(string name);         // public static property: its type
    public abstract IEnumerable<string> DeclaredStaticPropertyNames { get; }
    public abstract FamlMethod? DeclaredStaticMethod(string name, int parameters);
    // The parameter types of a delegate type's Invoke method (event handler signatures), or null (not a delegate, or not
    // known to this type system).
    public virtual IReadOnlyList<FamlType>? DelegateParameters => null;

    // C# name: global::Namespace.Outer.Inner, generic arguments included.
    public string CSharp => "global::" + FullName + (GenericArguments.Count == 0 ? "" : "<" + string.Join(", ", GenericArguments.Select(a => a.CSharp)) + ">");
    public override string ToString() => FullName;

    IEnumerable<FamlType> Hierarchy() { for (var t = this; t != null; t = t.BaseType) yield return t; }
    public bool Is(string fullName) => Hierarchy().Any(t => t.FullName == fullName) || Interfaces.Any(i => i.FullName == fullName);
    public bool Is(FamlType other) => Is(other.FullName);
    public FamlProperty? Property(string name) => Hierarchy().Select(t => t.DeclaredProperty(name)).FirstOrDefault(p => p != null);
    public FamlEvent? Event(string name) => Hierarchy().Select(t => t.DeclaredEvent(name)).FirstOrDefault(e => e != null);
    // The type that declares a public static field (DependencyProperty "XProperty", RoutedEvent "XEvent").
    public FamlType? StaticFieldOwner(string name) => Hierarchy().FirstOrDefault(t => t.DeclaredStaticField(name) != null);
    public FamlType? StaticPropertyOwner(string name) => Hierarchy().FirstOrDefault(t => t.DeclaredStaticProperty(name) != null);
    public FamlMethod? StaticMethod(string name, int parameters) => Hierarchy().Select(t => t.DeclaredStaticMethod(name, parameters)).FirstOrDefault(m => m != null);
    public string? ContentProperty => Hierarchy().Select(t => t.DeclaredContentProperty).FirstOrDefault(c => c != null);
    public string? Converter => Hierarchy().Select(t => t.DeclaredConverter).FirstOrDefault(c => c != null);
    // The property that holds x:Name (FrameworkElement.Name): a Name attribute is x:Name only on such types.
    public string? RuntimeNameProperty => Hierarchy().Select(t => t.DeclaredRuntimeNameProperty).FirstOrDefault(c => c != null);
    public FamlType? NullableUnderlying => FullName == "System.Nullable" && GenericArguments.Count == 1 ? GenericArguments[0] : null;
    // A static property by name, case-insensitively when no exact match (Brushes.Red, FontWeights.Bold, Cursors.Hand).
    public string? StaticPropertyName(string name, bool ignoreCase)
    {
        if (DeclaredStaticProperty(name) != null) return name;
        return ignoreCase ? DeclaredStaticPropertyNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) : null;
    }
    public FamlCollection Collection =>
        Is("System.Collections.IDictionary") ? FamlCollection.Dictionary
        : Is("System.Collections.IList") || Interfaces.Any(i => i.MetadataName == "ICollection`1" && i.FullName == "System.Collections.Generic.ICollection") ? FamlCollection.List
        : FamlCollection.None;
}

enum FamlCollection { None, List, Dictionary }

sealed record FamlProperty(string Name, FamlType Type, bool CanWrite, string? Converter, FamlType DeclaringType);
sealed record FamlEvent(string Name, FamlType HandlerType, FamlType DeclaringType);
sealed record FamlMethod(string Name, IReadOnlyList<FamlType> Parameters, FamlType? ReturnType, string? Converter, FamlType DeclaringType);
