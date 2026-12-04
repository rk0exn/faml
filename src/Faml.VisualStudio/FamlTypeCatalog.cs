using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Faml.VisualStudio
{
    /// <summary>
    /// The WPF types the editor checks and completes against, read like the FAML compiler reads them: the project's
    /// reference assemblies (<c>obj\...\faml\references.txt</c>, written by every FAML build) as metadata through
    /// MetadataLoadContext, so the editor knows exactly the project's WPF version and control libraries. Before the
    /// first build the installed .NET WindowsDesktop runtime is used, and the WPF of Visual Studio's own process last.
    /// Assemblies are read into memory (no file stays open, so builds can overwrite them). Every query is answered
    /// conservatively: what cannot be resolved is treated as unknown, never as an error.
    /// </summary>
    internal sealed class FamlTypeCatalog
    {
        public const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Assembly> _loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private readonly MetadataLoadContext _context;
        private readonly Dictionary<string, List<KeyValuePair<string, string>>> _xmlns = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Type> _types = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> _elementNames = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> _attached = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private readonly Dictionary<Type, string[]> _members = new Dictionary<Type, string[]>();
        private readonly Dictionary<Type, string[]> _propertyElements = new Dictionary<Type, string[]>();

        /// <summary>Where the types come from (for diagnostics): the references file, the runtime folder, or "Visual Studio".</summary>
        public string Source { get; }

        private FamlTypeCatalog(string source, IEnumerable<string> paths)
        {
            Source = source;
            foreach (var path in paths)
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !_paths.ContainsKey(name) && File.Exists(path)) _paths[name] = path;
            }
            _context = new MetadataLoadContext(new Resolver(this));
            foreach (var pair in _paths.ToList())
                if (MayDefineXmlns(pair.Value)) ReadXmlns(Load(pair.Key));
        }

        private FamlTypeCatalog(IEnumerable<Assembly> assemblies)
        {
            Source = "Visual Studio";
            foreach (var assembly in assemblies) { _loaded[assembly.GetName().Name] = assembly; ReadXmlns(assembly); }
        }

        // Framework facades and the base class library define no XAML namespaces: they are loaded only on demand.
        private static bool MayDefineXmlns(string path)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            if (path.IndexOf("Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase) >= 0 || path.IndexOf(@"\Facades\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("NETStandard.Library", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (file.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) || file.Equals("netstandard", StringComparison.OrdinalIgnoreCase)) return false;
            return !file.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || file.Equals("System.Xaml", StringComparison.OrdinalIgnoreCase)
                || file.StartsWith("System.Windows.", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class Resolver : MetadataAssemblyResolver
        {
            private readonly FamlTypeCatalog _catalog;
            public Resolver(FamlTypeCatalog catalog) => _catalog = catalog;
            public override Assembly Resolve(MetadataLoadContext context, AssemblyName assemblyName) => _catalog.LoadCore(context, assemblyName.Name);
        }

        private Assembly Load(string name) { lock (_gate) return name == null ? null : _context != null ? LoadCore(_context, name) : _loaded.TryGetValue(name, out var a) ? a : null; }

        private Assembly LoadCore(MetadataLoadContext context, string name)
        {
            if (name == null) return null;
            if (_loaded.TryGetValue(name, out var loaded)) return loaded;
            _loaded[name] = null;   // no recursion while loading
            if (_paths.TryGetValue(name, out var path))
            {
                try { loaded = context.LoadFromByteArray(File.ReadAllBytes(path)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is BadImageFormatException || ex is FileLoadException) { loaded = null; }
            }
            _loaded[name] = loaded;
            return loaded;
        }

        private void ReadXmlns(Assembly assembly)
        {
            if (assembly == null) return;
            try
            {
                string own = assembly.GetName().Name;
                bool wpf = own == "WindowsBase" || own == "System.Xaml" || assembly.GetReferencedAssemblies().Any(r => r.Name == "WindowsBase" || r.Name == "System.Xaml");
                if (!wpf) return;
                foreach (var a in assembly.GetCustomAttributesData())
                {
                    if (a.AttributeType.FullName != "System.Windows.Markup.XmlnsDefinitionAttribute" || a.ConstructorArguments.Count != 2) continue;
                    string uri = a.ConstructorArguments[0].Value as string, clr = a.ConstructorArguments[1].Value as string;
                    string target = a.NamedArguments.Where(n => n.MemberName == "AssemblyName").Select(n => n.TypedValue.Value as string).FirstOrDefault() ?? own;
                    if (uri == null || clr == null) continue;
                    if (!_xmlns.TryGetValue(uri, out var list)) _xmlns[uri] = list = new List<KeyValuePair<string, string>>();
                    var entry = new KeyValuePair<string, string>(clr, new AssemblyName(target).Name);
                    if (!list.Contains(entry)) list.Add(entry);
                }
            }
            catch (Exception ex) when (IsMetadataFailure(ex)) { }
        }

        private static bool IsMetadataFailure(Exception ex) =>
            ex is FileNotFoundException || ex is FileLoadException || ex is TypeLoadException || ex is BadImageFormatException || ex is NotSupportedException
            || ex is InvalidOperationException || ex is ArgumentException;

        // ---- Catalogs ---------------------------------------------------------------------------------------------

        private static readonly object CacheGate = new object();
        private static readonly Dictionary<string, KeyValuePair<long, FamlTypeCatalog>> Cache = new Dictionary<string, KeyValuePair<long, FamlTypeCatalog>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, KeyValuePair<DateTime, string>> ReferenceFiles = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Lazy<FamlTypeCatalog> DefaultCatalog = new Lazy<FamlTypeCatalog>(CreateDefault, isThreadSafe: true);

        /// <summary>The catalog without project context: the installed .NET WPF runtime, or Visual Studio's own WPF.</summary>
        public static FamlTypeCatalog Default => DefaultCatalog.Value;

        /// <summary>The catalog for a .faml file: its project's references after a build, otherwise <see cref="Default"/>.</summary>
        public static FamlTypeCatalog ForDocument(string famlPath)
        {
            string references = string.IsNullOrEmpty(famlPath) ? null : FindReferences(famlPath);
            if (references == null) return Default;
            long stamp;
            try { stamp = File.GetLastWriteTimeUtc(references).Ticks; }
            catch (IOException) { return Default; }
            lock (CacheGate)
            {
                if (Cache.TryGetValue(references, out var cached) && cached.Key == stamp) return cached.Value;
            }
            FamlTypeCatalog catalog;
            try { catalog = new FamlTypeCatalog(references, File.ReadAllLines(references).Select(l => l.Trim()).Where(l => l.Length > 0)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || IsMetadataFailure(ex)) { return Default; }
            lock (CacheGate) Cache[references] = new KeyValuePair<long, FamlTypeCatalog>(stamp, catalog);
            return catalog;
        }

        // The newest obj\<configuration>\<tfm>\faml\references.txt of the project that contains the file (looked up again
        // after 10 seconds, so a first build is picked up).
        private static string FindReferences(string famlPath)
        {
            lock (CacheGate)
            {
                if (ReferenceFiles.TryGetValue(famlPath, out var known) && DateTime.UtcNow - known.Key < TimeSpan.FromSeconds(10)) return known.Value;
            }
            string found = null;
            try
            {
                for (var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(famlPath))); directory != null; directory = directory.Parent)
                {
                    if (!directory.EnumerateFiles("*.*proj").Any(f => f.Extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase))) continue;
                    var obj = new DirectoryInfo(Path.Combine(directory.FullName, "obj"));
                    if (obj.Exists)
                        found = obj.EnumerateFiles("references.txt", SearchOption.AllDirectories)
                            .Where(f => string.Equals(f.Directory?.Name, "faml", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
                    break;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is ArgumentException) { }
            lock (CacheGate) ReferenceFiles[famlPath] = new KeyValuePair<DateTime, string>(DateTime.UtcNow, found);
            return found;
        }

        private static FamlTypeCatalog CreateDefault()
        {
            try
            {
                string root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
                string desktop = Latest(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App"), null);
                string core = desktop == null ? null : Latest(Path.Combine(root, "shared", "Microsoft.NETCore.App"), new DirectoryInfo(desktop).Name.Split('.')[0] + ".");
                if (desktop != null && core != null)
                    return new FamlTypeCatalog(desktop, Directory.EnumerateFiles(desktop, "*.dll").Concat(Directory.EnumerateFiles(core, "*.dll")));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || IsMetadataFailure(ex)) { }
            var runtime = new List<Assembly> { typeof(System.Windows.FrameworkElement).Assembly, typeof(System.Windows.UIElement).Assembly, typeof(System.Windows.DependencyObject).Assembly };
            try { runtime.Add(Assembly.Load("System.Xaml")); } catch (Exception ex) when (ex is IOException || ex is BadImageFormatException) { }
            return new FamlTypeCatalog(runtime);
        }

        // The highest version folder (optionally with a major-version prefix such as "11.").
        private static string Latest(string parent, string prefix)
        {
            if (!Directory.Exists(parent)) return null;
            return Directory.GetDirectories(parent)
                .Select(d => new { Path = d, Name = Path.GetFileName(d) })
                .Where(d => (prefix == null || d.Name.StartsWith(prefix, StringComparison.Ordinal)) && Version.TryParse(d.Name.Split('-')[0], out _))
                .OrderByDescending(d => Version.Parse(d.Name.Split('-')[0])).ThenByDescending(d => d.Name, StringComparer.Ordinal)
                .Select(d => d.Path).FirstOrDefault();
        }

        // ---- Queries ----------------------------------------------------------------------------------------------

        /// <summary>True when types of this XML namespace can be resolved (a mapped URI or clr-namespace with a known assembly).</summary>
        public bool CanResolve(string xmlNamespace)
        {
            if (string.IsNullOrEmpty(xmlNamespace)) return false;
            lock (_gate)
            {
                if (_xmlns.ContainsKey(xmlNamespace)) return true;
                return ParseClrNamespace(xmlNamespace, out _, out string assembly) && assembly != null && Load(assembly) != null;
            }
        }

        /// <summary>The type an element name stands for in an XML namespace, or null.</summary>
        public Type Resolve(string xmlNamespace, string name)
        {
            if (string.IsNullOrEmpty(xmlNamespace) || string.IsNullOrEmpty(name)) return null;
            string key = xmlNamespace + "|" + name;
            lock (_gate)
            {
                if (_types.TryGetValue(key, out var cached)) return cached;
                Type type = null;
                try
                {
                    if (ParseClrNamespace(xmlNamespace, out string clr, out string assembly))
                    {
                        string full = (clr.Length == 0 ? "" : clr + ".") + name;
                        type = assembly == null ? null : Load(assembly)?.GetType(full) ?? FindLoaded(full);
                    }
                    else if (_xmlns.TryGetValue(xmlNamespace, out var list))
                        foreach (var pair in list)
                            if ((type = Load(pair.Value)?.GetType(pair.Key + "." + name)) != null) break;
                }
                catch (Exception ex) when (IsMetadataFailure(ex)) { type = null; }
                if (type != null && !(type.IsPublic || type.IsNestedPublic)) type = null;
                _types[key] = type;
                return type;
            }
        }

        // A type forwarded from a facade (mscorlib's System.String in a .NET reference set): any loaded assembly.
        private Type FindLoaded(string fullName)
        {
            foreach (var assembly in _loaded.Values.Where(a => a != null).ToList())
            {
                try { var t = assembly.GetType(fullName); if (t != null) return t; }
                catch (Exception ex) when (IsMetadataFailure(ex)) { }
            }
            foreach (string core in new[] { "System.Runtime", "System.Private.CoreLib", "mscorlib", "netstandard" })
            {
                try { var t = Load(core)?.GetType(fullName); if (t != null) return t; }
                catch (Exception ex) when (IsMetadataFailure(ex)) { }
            }
            return null;
        }

        private static bool ParseClrNamespace(string xmlNamespace, out string clr, out string assembly)
        {
            clr = assembly = null;
            if (!xmlNamespace.StartsWith("clr-namespace:", StringComparison.Ordinal)) return false;
            var segments = xmlNamespace.Substring(14).Split(';');
            clr = segments[0].Trim();
            foreach (var s in segments.Skip(1))
                if (s.Trim().StartsWith("assembly=", StringComparison.Ordinal)) assembly = s.Trim().Substring(9).Trim();
            if (assembly != null && assembly.Length == 0) assembly = null;
            return true;
        }

        /// <summary>Names of the types that can be elements in an XML namespace (public, creatable, not generic).</summary>
        public IReadOnlyList<string> ElementNames(string xmlNamespace)
        {
            lock (_gate)
            {
                if (_elementNames.TryGetValue(xmlNamespace, out var cached)) return cached;
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var type in TypesOf(xmlNamespace))
                {
                    try
                    {
                        if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition || type.IsEnum || type.IsValueType && !type.IsPrimitive) continue;
                        if (Derives(type, "System.EventArgs") || Derives(type, "System.Exception") || Derives(type, "System.Attribute") || Derives(type, "System.Delegate")) continue;
                        if (type.GetConstructor(Type.EmptyTypes) == null) continue;
                        names.Add(type.Name);
                    }
                    catch (Exception ex) when (IsMetadataFailure(ex)) { }
                }
                var result = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                _elementNames[xmlNamespace] = result;
                return result;
            }
        }

        /// <summary>Attached properties and events of the types of an XML namespace: "Owner.Name".</summary>
        public IReadOnlyList<string> AttachedNames(string xmlNamespace)
        {
            lock (_gate)
            {
                if (_attached.TryGetValue(xmlNamespace, out var cached)) return cached;
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var type in TypesOf(xmlNamespace))
                {
                    try
                    {
                        if (type.IsGenericTypeDefinition || type.IsInterface) continue;
                        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                        {
                            var parameters = m.GetParameters();
                            if (m.Name.Length > 3 && m.Name.StartsWith("Set", StringComparison.Ordinal) && parameters.Length == 2) names.Add(type.Name + "." + m.Name.Substring(3));
                            else if (m.Name.Length > 10 && m.Name.StartsWith("Add", StringComparison.Ordinal) && m.Name.EndsWith("Handler", StringComparison.Ordinal) && parameters.Length == 2)
                                names.Add(type.Name + "." + m.Name.Substring(3, m.Name.Length - 10));
                        }
                    }
                    catch (Exception ex) when (IsMetadataFailure(ex)) { }
                }
                var result = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                _attached[xmlNamespace] = result;
                return result;
            }
        }

        private IEnumerable<Type> TypesOf(string xmlNamespace)
        {
            var result = new List<Type>();
            if (!_xmlns.TryGetValue(xmlNamespace, out var list)) return result;
            foreach (var group in list.GroupBy(p => p.Value))
            {
                var assembly = Load(group.Key);
                if (assembly == null) continue;
                Type[] types;
                try { types = assembly.GetExportedTypes(); }
                catch (Exception ex) when (IsMetadataFailure(ex) || ex is ReflectionTypeLoadException) { continue; }
                var namespaces = new HashSet<string>(group.Select(p => p.Key), StringComparer.Ordinal);
                result.AddRange(types.Where(t => !t.IsNested && t.Namespace != null && namespaces.Contains(t.Namespace)));
            }
            return result;
        }

        /// <summary>Settable (or collection) properties and the events of a type: the attributes it accepts.</summary>
        public IReadOnlyList<string> Members(Type type)
        {
            lock (_gate)
            {
                if (_members.TryGetValue(type, out var cached)) return cached;
                var names = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                        if (p.GetIndexParameters().Length == 0 && (p.GetSetMethod() != null || IsCollection(p.PropertyType))) names.Add(p.Name);
                    foreach (var e in type.GetEvents(BindingFlags.Public | BindingFlags.Instance)) names.Add(e.Name);
                }
                catch (Exception ex) when (IsMetadataFailure(ex)) { }
                var result = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                _members[type] = result;
                return result;
            }
        }

        /// <summary>Properties that can be written as property elements (<c>&lt;Type.Property&gt;</c>).</summary>
        public IReadOnlyList<string> PropertyElements(Type type)
        {
            lock (_gate)
            {
                if (_propertyElements.TryGetValue(type, out var cached)) return cached;
                var names = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                        if (p.GetIndexParameters().Length == 0 && (p.GetSetMethod() != null || IsCollection(p.PropertyType))) names.Add(p.Name);
                }
                catch (Exception ex) when (IsMetadataFailure(ex)) { }
                var result = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                _propertyElements[type] = result;
                return result;
            }
        }

        /// <summary>
        /// Whether an attribute name is a member of the type: a property, an event, or a dependency property or routed
        /// event field. Null when it cannot be determined (metadata missing).
        /// </summary>
        public bool? HasMember(Type type, string name)
        {
            lock (_gate)
            {
                try
                {
                    if (type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(p => p.Name == name && p.GetIndexParameters().Length == 0)) return true;
                    if (type.GetEvents(BindingFlags.Public | BindingFlags.Instance).Any(e => e.Name == name)) return true;
                    return HasStaticField(type, name + "Property") || HasStaticField(type, name + "Event");
                }
                catch (Exception ex) when (IsMetadataFailure(ex)) { return null; }
            }
        }

        /// <summary>Whether <c>Owner.Name</c> can be set on another element: attached property or event, or a member of the owner.</summary>
        public bool? HasAttachable(Type owner, string name)
        {
            lock (_gate)
            {
                try
                {
                    const BindingFlags Static = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                    if (owner.GetMethods(Static).Any(m => m.Name == "Set" + name || m.Name == "Get" + name || m.Name == "Add" + name + "Handler")) return true;
                }
                catch (Exception ex) when (IsMetadataFailure(ex)) { return null; }
            }
            return HasMember(owner, name);
        }

        private static bool HasStaticField(Type type, string name) =>
            type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).Any(f => f.Name == name);

        private static bool IsCollection(Type type)
        {
            try
            {
                return type.GetInterfaces().Any(i => i.FullName == "System.Collections.IList" || i.FullName == "System.Collections.IDictionary"
                    || i.IsGenericType && i.Name == "ICollection`1" && i.Namespace == "System.Collections.Generic");
            }
            catch (Exception ex) when (IsMetadataFailure(ex)) { return false; }
        }

        private static bool Derives(Type type, string fullName)
        {
            for (var t = type.BaseType; t != null; t = t.BaseType) if (t.FullName == fullName) return true;
            return false;
        }
    }
}
