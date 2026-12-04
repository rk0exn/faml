using Microsoft.CodeAnalysis;

// FamlTypeSystem over the Roslyn compilation: the same model as the command-line compiler's reflection reader, so the
// source generator also resolves types of the project itself (and their internal members).
sealed class RoslynTypeSystem(Compilation compilation) : FamlTypeSystem
{
    readonly Dictionary<string, FamlType?> cache = new(StringComparer.Ordinal);
    readonly Dictionary<ITypeSymbol, RoslynType> wrappers = new(SymbolEqualityComparer.Default);
    List<(string, string, string)>? xmlns;

    internal bool Accessible(ISymbol symbol) => compilation.IsSymbolAccessibleWithin(symbol, compilation.Assembly);

    public override IReadOnlyList<(string Xmlns, string ClrNamespace, string Assembly)> XmlnsDefinitions
    {
        get
        {
            if (xmlns != null) return xmlns;
            xmlns = [];
            foreach (var assembly in new[] { compilation.Assembly }.Concat(compilation.SourceModule.ReferencedAssemblySymbols))
                foreach (var a in assembly.GetAttributes())
                {
                    if (a.AttributeClass?.Name != "XmlnsDefinitionAttribute" || a.ConstructorArguments.Length != 2) continue;
                    if (a.ConstructorArguments[0].Value is not string uri || a.ConstructorArguments[1].Value is not string clr) continue;
                    string target = a.NamedArguments.FirstOrDefault(n => n.Key == "AssemblyName").Value.Value as string ?? assembly.Name;
                    xmlns.Add((uri, clr, target.Split(',')[0].Trim()));
                }
            return xmlns;
        }
    }

    public override FamlType? Find(string fullName) => Find(fullName, null);

    public override FamlType? Find(string clrNamespace, string name, string? assembly) =>
        Find(clrNamespace.Length == 0 ? name : clrNamespace + "." + name, assembly);

    FamlType? Find(string fullName, string? assembly)
    {
        string key = (assembly ?? "") + "|" + fullName;
        if (cache.TryGetValue(key, out var known)) return known;
        INamedTypeSymbol? found = null;
        // Nested types: Outer.Inner is Outer+Inner in metadata.
        for (string metadata = fullName; found == null; )
        {
            found = compilation.GetTypesByMetadataName(metadata)
                .FirstOrDefault(t => (assembly == null || string.Equals(t.ContainingAssembly.Name, assembly, StringComparison.OrdinalIgnoreCase)) && Accessible(t));
            int dot = metadata.LastIndexOf('.');
            if (found != null || dot < 0) break;
            metadata = metadata[..dot] + "+" + metadata[(dot + 1)..];
        }
        var result = found != null ? Wrap(found) : null;
        cache[key] = result;
        return result;
    }

    internal RoslynType Wrap(ITypeSymbol t)
    {
        if (!wrappers.TryGetValue(t, out var w)) wrappers[t] = w = new RoslynType(this, t);
        return w;
    }

    internal static string? TypeName(TypedConstant value) => value.Value switch
    {
        ITypeSymbol t => FullNameOf(t),
        string s => s.Split(',')[0].Trim().Replace('+', '.'),
        _ => null
    };

    internal static string FullNameOf(ITypeSymbol t)
    {
        if (t is IArrayTypeSymbol array) return FullNameOf(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]";
        if (t.ContainingType != null) return FullNameOf(t.ContainingType) + "." + t.Name;
        var ns = t.ContainingNamespace;
        return ns == null || ns.IsGlobalNamespace ? t.Name : ns.ToDisplayString() + "." + t.Name;
    }

    // [TypeConverter] of a symbol, by full name.
    internal static string? ConverterOf(IEnumerable<AttributeData> attributes) => attributes
        .Where(a => a.AttributeClass is { Name: "TypeConverterAttribute" } c && FullNameOf(c) == "System.ComponentModel.TypeConverterAttribute" && a.ConstructorArguments.Length == 1)
        .Select(a => TypeName(a.ConstructorArguments[0])).FirstOrDefault();

    internal sealed class RoslynType(RoslynTypeSystem system, ITypeSymbol type) : FamlType
    {
        INamedTypeSymbol? Named => type as INamedTypeSymbol;
        IEnumerable<ISymbol> Members(string name) => type.GetMembers(name).Where(system.Accessible);

        public override string FullName => FullNameOf(type);
        public override string Name => type.Name;
        public override string Assembly => type.ContainingAssembly?.Name ?? "";
        public override FamlType? BaseType => type.BaseType is { } b ? system.Wrap(b) : null;
        public override IEnumerable<FamlType> Interfaces => type.AllInterfaces.Select(system.Wrap);
        public override IReadOnlyList<FamlType> GenericArguments =>
            Named is { IsGenericType: true } n && !n.IsUnboundGenericType && !SymbolEqualityComparer.Default.Equals(n, n.OriginalDefinition)
                ? n.TypeArguments.Select(a => (FamlType)system.Wrap(a)).ToList() : [];
        public override string MetadataName => type.MetadataName;
        public override bool IsEnum => type.TypeKind == TypeKind.Enum;
        public override string? EnumUnderlyingType => (type as INamedTypeSymbol)?.EnumUnderlyingType is { } u ? FullNameOf(u) : null;
        public override bool IsFlags => type.GetAttributes().Any(a => a.AttributeClass is { } c && FullNameOf(c) == "System.FlagsAttribute");
        public override bool IsValueType => type.IsValueType;
        public override bool IsAbstract => type.IsAbstract;
        public override bool IsInterface => type.TypeKind == TypeKind.Interface;
        public override bool HasPublicDefaultConstructor => type.IsValueType || Named?.InstanceConstructors.Any(c => c.Parameters.Length == 0 && system.Accessible(c)) == true;
        public override IReadOnlyList<string> EnumNames => IsEnum ? type.GetMembers().OfType<IFieldSymbol>().Where(f => f.IsConst).Select(f => f.Name).ToList() : [];
        public override string? DeclaredContentProperty => type.GetAttributes()
            .Where(a => a.AttributeClass is { } c && FullNameOf(c) == "System.Windows.Markup.ContentPropertyAttribute" && a.ConstructorArguments.Length == 1)
            .Select(a => a.ConstructorArguments[0].Value as string).FirstOrDefault();
        public override string? DeclaredConverter => ConverterOf(type.GetAttributes());
        public override string? DeclaredRuntimeNameProperty => type.GetAttributes()
            .Where(a => a.AttributeClass is { } c && FullNameOf(c) == "System.Windows.Markup.RuntimeNamePropertyAttribute" && a.ConstructorArguments.Length == 1)
            .Select(a => a.ConstructorArguments[0].Value as string).FirstOrDefault();

        public override FamlProperty? DeclaredProperty(string name)
        {
            var p = Members(name).OfType<IPropertySymbol>().FirstOrDefault(x => !x.IsStatic && !x.IsIndexer && x.GetMethod != null && system.Accessible(x.GetMethod));
            if (p == null) return null;
            return new FamlProperty(p.Name, system.Wrap(p.Type), p.SetMethod != null && system.Accessible(p.SetMethod), ConverterOf(p.GetAttributes()), this);
        }
        public override FamlEvent? DeclaredEvent(string name)
        {
            var e = Members(name).OfType<IEventSymbol>().FirstOrDefault(x => !x.IsStatic);
            return e != null ? new FamlEvent(e.Name, system.Wrap(e.Type), this) : null;
        }
        public override FamlType? DeclaredStaticField(string name) =>
            Members(name).OfType<IFieldSymbol>().FirstOrDefault(f => f.IsStatic) is { } f ? system.Wrap(f.Type) : null;
        public override FamlType? DeclaredStaticProperty(string name) =>
            Members(name).OfType<IPropertySymbol>().FirstOrDefault(p => p.IsStatic && p.GetMethod != null) is { } p ? system.Wrap(p.Type) : null;
        public override IEnumerable<string> DeclaredStaticPropertyNames =>
            type.GetMembers().OfType<IPropertySymbol>().Where(p => p.IsStatic && system.Accessible(p)).Select(p => p.Name);
        public override FamlMethod? DeclaredStaticMethod(string name, int parameters)
        {
            var m = Members(name).OfType<IMethodSymbol>().FirstOrDefault(x => x.IsStatic && !x.IsGenericMethod && x.Parameters.Length == parameters);
            if (m == null) return null;
            return new FamlMethod(m.Name, m.Parameters.Select(p => (FamlType)system.Wrap(p.Type)).ToList(),
                m.ReturnsVoid ? null : system.Wrap(m.ReturnType), ConverterOf(m.GetAttributes()), this);
        }
    }
}
