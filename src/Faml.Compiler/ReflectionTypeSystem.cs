using System.Reflection;
using System.Runtime.InteropServices;
using static FamlText;

// FamlTypeSystem over reference assemblies, read with reflection through MetadataLoadContext: the assemblies are
// inspected as metadata only (no code runs, any target framework: .NET or .NET Framework reference assemblies).
sealed class ReflectionTypeSystem : FamlTypeSystem, IDisposable
{
    readonly MetadataLoadContext context;
    readonly List<Assembly> assemblies = [];
    readonly Dictionary<string, Assembly> byName = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, FamlType?> cache = new(StringComparer.Ordinal);
    readonly Dictionary<Type, ReflectionType> wrappers = [];
    List<(string, string, string)>? xmlns;

    public ReflectionTypeSystem(IEnumerable<string> referencePaths)
    {
        // One assembly per simple name (the first wins, as in the compiler's reference list).
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in referencePaths)
        {
            if (!File.Exists(path)) continue;
            var name = Path.GetFileNameWithoutExtension(path);
            paths.TryAdd(name, Path.GetFullPath(path));
        }
        if (paths.Count == 0) throw new FamlException(L("コンパイルに使う参照アセンブリがありません。", "No reference assemblies to compile against."));
        context = new MetadataLoadContext(new PathAssemblyResolver(paths.Values));
        foreach (var path in paths.Values)
        {
            try { var a = context.LoadFromAssemblyPath(path); assemblies.Add(a); byName.TryAdd(a.GetName().Name ?? "", a); }
            catch (BadImageFormatException) { }   // native or non-assembly files in the reference list
            catch (FileLoadException) { }
            catch (InvalidOperationException) { }  // a module without an assembly definition
        }
    }

    public void Dispose() => context.Dispose();

    // References for a direct command-line call without --references: the installed WPF runtime (the newest
    // Microsoft.WindowsDesktop.App and the matching Microsoft.NETCore.App shared frameworks).
    public static IReadOnlyList<string> InstalledWpfReferences()
    {
        var core = RuntimeEnvironment.GetRuntimeDirectory();
#if NETFRAMEWORK
        // .NET Framework: the framework directory and its WPF subdirectory.
        // The directory also holds native DLLs and metadata-only modules, which are no assemblies: keep the assemblies.
        return Directory.GetFiles(Path.Combine(core, "WPF"), "*.dll").Concat(Directory.GetFiles(core, "*.dll")).Where(IsAssembly).ToList();
#else
        var dir = Path.GetFullPath(Path.Combine(core, "..", "..", "Microsoft.WindowsDesktop.App"));
        // Same major version as the runtime the compiler runs on, else the newest.
        var desktop = (Directory.Exists(dir) ? Directory.GetDirectories(dir) : [])
            .Select(d => (d, v: Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : null))
            .Where(x => x.v != null && File.Exists(Path.Combine(x.d, "PresentationFramework.dll")))
            .OrderByDescending(x => x.v!.Major == Environment.Version.Major).ThenByDescending(x => x.v)
            .Select(x => x.d).FirstOrDefault()
            ?? throw new FamlException(L("WPF ランタイム (Microsoft.WindowsDesktop.App) が見つかりません。--references を指定してください。", "The WPF runtime (Microsoft.WindowsDesktop.App) was not found; pass --references."));
        // WPF first: Microsoft.NETCore.App has façades with the same names (WindowsBase.dll).
        return Directory.GetFiles(desktop, "*.dll").Concat(Directory.GetFiles(core, "*.dll")).ToList();
#endif
    }

    // A managed assembly (an image with metadata and an assembly definition), not a native DLL or a module.
    static bool IsAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            return pe.HasMetadata && System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe).IsAssembly;
        }
        catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException) { return false; }
    }

    public override IReadOnlyList<(string Xmlns, string ClrNamespace, string Assembly)> XmlnsDefinitions
    {
        get
        {
            if (xmlns != null) return xmlns;
            xmlns = [];
            foreach (var assembly in assemblies)
            {
                // [XmlnsDefinition] is defined in System.Xaml (WindowsBase before .NET 4): other assemblies cannot carry it.
                string self = assembly.GetName().Name ?? "";
                if (self is not ("System.Xaml" or "WindowsBase") && !assembly.GetReferencedAssemblies().Any(r => r.Name is "System.Xaml" or "WindowsBase")) continue;
                IList<CustomAttributeData> attributes;
                try { attributes = assembly.GetCustomAttributesData(); } catch (Exception ex) when (ex is FileNotFoundException or TypeLoadException) { continue; }
                foreach (var a in attributes)
                {
                    try
                    {
                        if (a.AttributeType.Name != "XmlnsDefinitionAttribute" || a.ConstructorArguments.Count != 2) continue;
                        string? uri = a.ConstructorArguments[0].Value as string, clr = a.ConstructorArguments[1].Value as string;
                        if (uri == null || clr == null) continue;
                        // AssemblyName: the types live in another assembly (type forwarding façades).
                        string target = a.NamedArguments.FirstOrDefault(n => n.MemberName == "AssemblyName").TypedValue.Value as string ?? assembly.GetName().Name!;
                        xmlns.Add((uri, clr, target.Split(',')[0].Trim()));
                    }
                    catch (Exception ex) when (ex is FileNotFoundException or TypeLoadException) { }
                }
            }
            return xmlns;
        }
    }

    public override FamlType? Find(string fullName)
    {
        if (cache.TryGetValue(fullName, out var known)) return known;
        Type? found = null;
        foreach (var assembly in assemblies)
        {
            found = Lookup(assembly, fullName);
            if (found != null) break;
        }
        var result = found != null && Visible(found) ? Wrap(found) : null;
        cache[fullName] = result;
        return result;
    }

    public override FamlType? Find(string clrNamespace, string name, string? assembly)
    {
        string fullName = clrNamespace.Length == 0 ? name : clrNamespace + "." + name;
        if (assembly == null) return Find(fullName);
        string key = assembly + "|" + fullName;
        if (cache.TryGetValue(key, out var known)) return known;
        var found = byName.TryGetValue(assembly, out var a) ? Lookup(a, fullName) : null;
        var result = found != null && Visible(found) ? Wrap(found) : null;
        cache[key] = result;
        return result;
    }

    static Type? Lookup(Assembly assembly, string fullName)
    {
        try
        {
            var t = assembly.GetType(fullName, false);
            if (t != null) return t;
            // Nested type: Outer.Inner -> Outer+Inner.
            for (int i = fullName.LastIndexOf('.'); i > 0; i = fullName.LastIndexOf('.', i - 1))
            {
                var outer = assembly.GetType(fullName[..i], false);
                if (outer != null) return outer.GetNestedType(fullName[(i + 1)..].Replace('.', '+'), BindingFlags.Public);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or TypeLoadException or BadImageFormatException) { }
        return null;
    }

    static bool Visible(Type t) => t.IsPublic || t.IsNestedPublic && t.DeclaringType != null && Visible(t.DeclaringType);

    internal ReflectionType Wrap(Type t)
    {
        if (!wrappers.TryGetValue(t, out var w)) wrappers[t] = w = new ReflectionType(this, t);
        return w;
    }

    internal static string? ConverterName(IEnumerable<CustomAttributeData> attributes)
    {
        foreach (var a in attributes)
        {
            if (a.AttributeType.FullName != "System.ComponentModel.TypeConverterAttribute" || a.ConstructorArguments.Count != 1) continue;
            return a.ConstructorArguments[0].Value switch
            {
                Type t => FullNameOf(t),
                string s => s.Split(',')[0].Trim().Replace('+', '.'),
                _ => null
            };
        }
        return null;
    }

    internal static string FullNameOf(Type t)
    {
        if (t.IsNested && t.DeclaringType != null) return FullNameOf(t.DeclaringType) + "." + Strip(t.Name);
        return (string.IsNullOrEmpty(t.Namespace) ? "" : t.Namespace + ".") + Strip(t.Name);
    }
    static string Strip(string name) { int i = name.IndexOf('`'); return i < 0 ? name : name[..i]; }

    internal sealed class ReflectionType(ReflectionTypeSystem system, Type type) : FamlType
    {
        const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public;
        IReadOnlyList<CustomAttributeData>? attributes;
        IReadOnlyList<CustomAttributeData> Attributes => attributes ??= Safe(() => type.GetCustomAttributesData().ToList(), []);
        static T Safe<T>(Func<T> f, T fallback) { try { return f(); } catch (Exception ex) when (ex is FileNotFoundException or TypeLoadException) { return fallback; } }

        public override string FullName => FullNameOf(type);
        public override string Name => Strip(type.Name);
        public override string Assembly => type.Assembly.GetName().Name ?? "";
        public override FamlType? BaseType => Safe(() => type.BaseType, null) is { } b ? system.Wrap(b) : null;
        public override IEnumerable<FamlType> Interfaces => Safe(() => type.GetInterfaces(), []).Select(system.Wrap);
        public override IReadOnlyList<FamlType> GenericArguments => type.IsConstructedGenericType ? type.GenericTypeArguments.Select(system.Wrap).ToList() : [];
        public override string MetadataName => type.Name;
        public override bool IsEnum => Safe(() => type.IsEnum, false);
        public override string? EnumUnderlyingType => IsEnum ? Safe(() => type.GetEnumUnderlyingType().FullName, null) : null;
        public override bool IsFlags => Attributes.Any(a => a.AttributeType.FullName == "System.FlagsAttribute");
        public override bool IsValueType => Safe(() => type.IsValueType, false);
        public override bool IsAbstract => type.IsAbstract;
        public override bool IsInterface => type.IsInterface;
        public override bool HasPublicDefaultConstructor => type.IsValueType || Safe(() => type.GetConstructor(Type.EmptyTypes) != null, false);
        public override IReadOnlyList<string> EnumNames => IsEnum ? type.GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.Name).ToList() : [];
        public override string? DeclaredContentProperty =>
            Attributes.FirstOrDefault(a => a.AttributeType.FullName == "System.Windows.Markup.ContentPropertyAttribute" && a.ConstructorArguments.Count == 1)?.ConstructorArguments[0].Value as string;
        public override string? DeclaredConverter => ConverterName(Attributes);
        public override string? DeclaredRuntimeNameProperty =>
            Attributes.FirstOrDefault(a => a.AttributeType.FullName == "System.Windows.Markup.RuntimeNamePropertyAttribute" && a.ConstructorArguments.Count == 1)?.ConstructorArguments[0].Value as string;

        public override FamlProperty? DeclaredProperty(string name)
        {
            var p = Safe(() => type.GetProperties(Declared | BindingFlags.Instance).FirstOrDefault(x => x.Name == name && x.GetIndexParameters().Length == 0 && x.GetGetMethod() != null), null);
            if (p == null) return null;
            return new FamlProperty(p.Name, system.Wrap(p.PropertyType), p.GetSetMethod() != null, Safe(() => ConverterName(p.GetCustomAttributesData()), null), this);
        }
        public override FamlEvent? DeclaredEvent(string name)
        {
            var e = Safe(() => type.GetEvent(name, Declared | BindingFlags.Instance), null);
            return e?.EventHandlerType is { } h ? new FamlEvent(e.Name, system.Wrap(h), this) : null;
        }
        public override FamlType? DeclaredStaticField(string name)
        {
            var f = Safe(() => type.GetField(name, Declared | BindingFlags.Static), null);
            return f != null ? system.Wrap(f.FieldType) : null;
        }
        public override FamlType? DeclaredStaticProperty(string name)
        {
            var p = Safe(() => type.GetProperties(Declared | BindingFlags.Static).FirstOrDefault(x => x.Name == name && x.GetGetMethod() != null), null);
            return p != null ? system.Wrap(p.PropertyType) : null;
        }
        public override IEnumerable<string> DeclaredStaticPropertyNames => Safe(() => type.GetProperties(Declared | BindingFlags.Static).Select(p => p.Name).ToList(), []);
        public override IReadOnlyList<FamlType>? DelegateParameters =>
            Safe(() => type.BaseType?.FullName == "System.MulticastDelegate" ? type.GetMethod("Invoke")?.GetParameters().Select(p => (FamlType)system.Wrap(p.ParameterType)).ToList() : null, null);
        public override FamlMethod? DeclaredStaticMethod(string name, int parameters)
        {
            var m = Safe(() => type.GetMethods(Declared | BindingFlags.Static).FirstOrDefault(x => x.Name == name && !x.IsGenericMethodDefinition && x.GetParameters().Length == parameters), null);
            if (m == null) return null;
            return new FamlMethod(m.Name, m.GetParameters().Select(p => (FamlType)system.Wrap(p.ParameterType)).ToList(),
                m.ReturnType.FullName == "System.Void" ? null : system.Wrap(m.ReturnType), Safe(() => ConverterName(m.GetCustomAttributesData()), null), this);
        }
    }
}
