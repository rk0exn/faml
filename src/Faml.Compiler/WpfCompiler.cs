using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using static FamlText;

// A type named in markup: its C# name and, when the type system knows it, its metadata. Types the type system does
// not know (types of the project being compiled, for the command-line compiler) are compiled the way FAML 1.x did:
// the C# compiler binds their members and literals are converted at run time.
sealed record TypeRef(string Name, FamlType? Info)
{
    public static TypeRef Of(FamlType type) => new(type.CSharp, type);
    public bool Is(string fullName) => Info?.Is(fullName) == true;
}

// A property or event of an element, resolved from metadata.
sealed record Member(string Name, FamlType Type, string? Converter, string? Dp, FamlType? AttachedOwner, FamlEvent? Event, string? RoutedEvent, bool CanWrite)
{
    public bool IsEvent => Event != null;
}

// Emits normal WPF API calls; no runtime XAML loader and no reflection is used. Every type, member, content property,
// collection and literal conversion is resolved at build time from the FamlTypeSystem (reference assemblies).
// baseUri: the markup's base URI (pack://application:,,,/Assembly;component/Folder/), against which relative image,
// font and resource dictionary locations resolve, as XAML resolves them against its BAML's URI. Null: the application root.
sealed class WpfCompiler(FamlTypeSystem types, string? baseUri = null)
{
    const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
    const string D = "http://schemas.microsoft.com/expression/blend/2008";
    const string MC = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    // FAML directives (declare @xmlns:faml "urn:faml" and list the prefix in mc:Ignorable so XAML tools skip them).
    const string FamlDirectives = "urn:faml";
    StringBuilder code = new();
    readonly StringBuilder members = new();   // additional generated members (faml:Async resource builder)
    bool inAsync, asyncResources;
    // faml:Async: the dictionary element and the index of each of its entries (shared by the UI-thread lazy dictionary
    // and the background prebuilder, which hands entries over by index).
    XElement? asyncRoot;
    readonly Dictionary<XElement,int> asyncEntries = [];
    string rootLocal = "";
    readonly List<(string type,string name,string modifier)> fields = [];
    readonly HashSet<string> names = new(StringComparer.Ordinal);
    readonly List<string> scopes = [];
    // Template factory elements whose instances need code (collections, Resources, CLR properties, CLR events):
    // the code runs in a per-instance initializer attached to the factory (see __famlInitProperty).
    readonly Dictionary<string,(StringBuilder body,string instance,string parameter)> inits = [];
    string ns = "", rootClass = "", classModifier = "";
    int id;
    bool usesDefer, usesRuntimeConvert, usesInit, usesLazy, rootIsApplication, rootNameScope;
    int initDepth;
    // Dictionaries created as __FamlResources: their entries are created on first lookup (see LazyHelper).
    readonly HashSet<string> lazyDictionaries = new(StringComparer.Ordinal);
    // C# keywords (reserved): names that cannot be fields, handlers or namespaces in the generated code.
    static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while", "global",
    };
    static bool Ident(string s) => Regex.IsMatch(s, @"^[A-Za-z_][A-Za-z0-9_]*$") && !Keywords.Contains(s);
    // Namespaces whose attributes and elements are skipped: design-time (d:), markup compatibility (mc:) and every
    // namespace listed in an mc:Ignorable attribute (PresentationOptions:Freeze, ...). FAML directives are never skipped.
    readonly HashSet<string> ignorable = new(StringComparer.Ordinal) { D, MC };
    bool Ignorable(XNamespace n) => ignorable.Contains(n.NamespaceName) && n.NamespaceName != FamlDirectives;
    // The root object as its base class: a field generated for an x:Name never hides an inherited member it assigns.
    string rootVar = "this";
    static FamlException Err(XObject o, string s) { var li=(IXmlLineInfo)o; return new FamlException(li.HasLineInfo() ? $"line {li.LineNumber}, column {li.LinePosition}: {s}" : s); }
    static string Lit(string s) => WpfValues.Quote(s);
    static string Normal(string s) => FamlSyntax.NormalizeNamespaces(s);
    void Line(string s) => code.Append("        ").AppendLine(s);
    string Tmp()=>"__faml"+(id++).ToString(CultureInfo.InvariantCulture);

    // Event handlers named in markup (methods of the class being compiled) and their delegate types (null: not known to
    // the build). The F# backend declares them as abstract members of the generated base class.
    readonly List<(string Name,FamlType? HandlerType)> handlers = [];
    string asyncBody = "";
    // Standalone (X2CC): the generated class needs WPF only. The one type of the FAML library the C# code uses (the
    // template Track that accepts its Thumb) is generated as a nested class instead.
    public bool Standalone { get; init; }
    bool usesTrack;
    int bodyStart;
    TypeRef rootType = new("", null);
    bool main;

    public string Compile(string input)
    {
        Generate(input,false);
        return RenderCSharp();
    }

    // The parts of the generated class, for the F# backend (FsharpCompiler): the statements of InitializeComponent (after
    // its once-only guard) and of the faml:Async background builder are C# that FsharpCompiler translates.
    internal sealed record Parts(string Namespace, string ClassName, string ClassModifier, TypeRef RootType, bool RootIsApplication,
        IReadOnlyList<(string Type,string Name,string Modifier)> Fields, IReadOnlyList<(string Name,FamlType? HandlerType)> Handlers,
        string Body, string AsyncBody, int AsyncEntries, bool AsyncResources);

    internal Parts GenerateParts(string input)
    {
        Generate(input,true);
        return new Parts(ns,rootClass,classModifier.Trim(),rootType,rootIsApplication,fields,handlers,code.ToString(bodyStart,code.Length-bodyStart),asyncBody,asyncEntries.Count,asyncResources);
    }

    void Generate(string input, bool fsharp)
    {
        using var reader=XmlReader.Create(new StringReader(Normal(input)),new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null });
        var doc=XDocument.Load(reader,LoadOptions.SetLineInfo|LoadOptions.PreserveWhitespace);
        var root=doc.Root ?? throw new FamlException(L("ドキュメントにルート要素がありません。", "Document must have a root element."));
        var full=(string?)root.Attribute(XName.Get("Class",X)) ?? throw Err(root,L("ルート要素には x:Class が必要です。", "Root requires x:Class."));
        var parts=full.Split('.'); if(parts.Any(p=>!Ident(p))) throw Err(root,L("x:Class が不正です。", "Invalid x:Class."));
        rootClass=parts[^1]; ns=string.Join(".",parts,0,parts.Length-1);
        // x:ClassModifier (as in XAML: public or internal; the VB spellings too). Without it the generated part has no
        // modifier and the code-behind decides.
        if(root.Attribute(XName.Get("ClassModifier",X)) is { } classModifierAttribute)
            classModifier=AccessModifier(classModifierAttribute,false)+" ";
        foreach(var a in root.DescendantsAndSelf().Select(x=>x.Attribute(XName.Get("Ignorable",MC))).Where(a=>a!=null))
            foreach(var prefix in a!.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
                if(a.Parent!.GetNamespaceOfPrefix(prefix) is { } n) ignorable.Add(n.NamespaceName);
        var type=Type(root.Name,root);
        rootLocal=root.Name.LocalName;
        rootVar=$"(({type.Name})this)";
        rootIsApplication=type.Is("System.Windows.Application") || type.Info==null && rootLocal=="Application";
        rootNameScope=type.Info!=null ? type.Is("System.Windows.FrameworkElement") || type.Is("System.Windows.FrameworkContentElement")
            : rootLocal is not ("Application" or "ResourceDictionary");
        rootType=type;
        // F# has no generated Main: the entry point is the last file of an F# project, written by hand.
        main=rootIsApplication && !fsharp;
        if(root.Attribute(XName.Get("Main",FamlDirectives)) is { } mainAttribute)
        {
            if(!rootIsApplication) throw Err(mainAttribute,L("faml:Main は Application のルート要素にだけ指定できます。", "faml:Main applies to an Application root."));
            if(!bool.TryParse(mainAttribute.Value,out main)) throw Err(mainAttribute,L("faml:Main には True または False を指定してください。", "faml:Main must be True or False."));
            if(main && fsharp) throw Err(mainAttribute,L("F# では faml:Main を使えません。エントリ ポイント ([<EntryPoint>]) はプロジェクトの最後のファイルに記述してください。", "faml:Main is not available in F#: write the entry point ([<EntryPoint>]) in the last file of the project."));
        }
        scopes.Add("this");
        Line("if (__famlInitialized) return;");
        Line("__famlInitialized = true;");
        bodyStart=code.Length;
        if(rootNameScope) Line("global::System.Windows.NameScope.SetNameScope(this, new global::System.Windows.NameScope());");
        int asyncStart=code.Length;
        BeginInit(rootVar,type);
        Attributes(root,rootVar,type,null,false,true);
        Children(root,rootVar,type,null,false);
        EndInit(rootVar,type);
        // Without the generated Main (faml:Main="False"), the background resource builder starts here.
        if(asyncResources && !main) code.Insert(asyncStart,"        __famlStartResources();\n");
    }

    string RenderCSharp()
    {
        var type=rootType;
        // Consumers targeting .NET Framework commonly retain the SDK default C# 7.3.
        // Emit syntax usable there without changing the consuming project's LangVersion.
        var result=new StringBuilder("// <auto-generated/>\n#pragma warning disable CS0618, CS8600, CS8602, CS8603, CS8604, CS8618, CS8625\n");
        if(ns.Length>0) result.Append("namespace ").Append(ns).AppendLine("\n{");
        result.Append(classModifier).Append("partial class ").Append(rootClass).Append(" : ").Append(type.Name).AppendLine("\n{");
        foreach(var (t,n,m) in fields) result.Append("    ").Append(m).Append(' ').Append(t).Append(' ').Append(n).AppendLine(" = null;");
        result.AppendLine("    private bool __famlInitialized;\n    public void InitializeComponent()\n    {");
        result.Append(code).AppendLine("    }");
        if(rootIsApplication && main)
        {
            result.Append("    [global::System.STAThread] public static void Main() { ").Append(asyncResources ? "__famlStartResources(); " : "").Append("__famlWarmUp(); var app = new ").Append(rootClass).AppendLine("(); app.InitializeComponent(); app.Run(); }");
            result.Append(WarmUp.Replace("$APP$", rootClass));
        }
        if(usesDefer) result.Append(DeferHelper);
        if(asyncResources) result.Append(members).Append(AsyncHelper);
        if(usesInit) result.Append(InitHelper.Replace("$CLASS$", rootClass));
        if(usesLazy) result.Append(LazyHelper);
        if(usesLazy) result.Append(asyncResources
            ? $"    private static readonly object[] __famlPrebuilt = new object[{asyncEntries.Count}];\n    private static object __famlPrebuiltEntry(int index) {{ return __famlTakePrebuilt(index); }}\n"
              + "    // An entry of a faml:Async dictionary built on the UI thread is frozen or sealed like a prebuilt one, so it\n"
              + "    // behaves the same whichever thread built it.\n"
              + "    private static void __famlSettle(object value) { try { __famlDetach(value); } catch (global::System.Exception) { } }\n"
            : "    private static object __famlPrebuiltEntry(int index) { return null; }\n    private static void __famlSettle(object value) { }\n");
        if(usesRuntimeConvert) result.Append(RuntimeConvertHelper);
        if(usesTrack) result.Append(TrackHelper);
        result.AppendLine(@"    private static void __famlBeginInit(object instance) { if (instance is global::System.ComponentModel.ISupportInitialize init) init.BeginInit(); }
    private static void __famlEndInit(object instance) { if (instance is global::System.ComponentModel.ISupportInitialize init) init.EndInit(); }
    // StaticResource: the enclosing objects' dictionaries (elements, styles, templates, dictionaries being built), innermost
    // first, then the application and the theme (system) resources, as XAML resolves it.
    private static object __famlFindResource(object key, params object[] scopes)
    {
        object value;
        if (__famlFindLocalResource(key, scopes, out value)) return value;
        var current = global::System.Windows.Application.Current;
        if (current != null && current.Resources.Contains(key)) return current.Resources[key];
        value = new global::System.Windows.FrameworkElement().TryFindResource(key);
        if (value != null) return value;
        throw new global::System.Windows.ResourceReferenceKeyNotFoundException(""FAML static resource was not found: "" + key, key);
    }
    // faml:Async background builder: only the dictionary being built (never the application's, owned by the UI thread).
    private static object __famlFindAsyncResource(object key, params object[] scopes)
    {
        object value;
        if (__famlFindLocalResource(key, scopes, out value)) return value;
        throw new global::System.Windows.ResourceReferenceKeyNotFoundException(""FAML static resource was not found: "" + key, key);
    }
    private static bool __famlFindLocalResource(object key, object[] scopes, out object value)
    {
        for (int i = scopes.Length - 1; i >= 0; i--)
        {
            global::System.Windows.ResourceDictionary d = null;
            var fe = scopes[i] as global::System.Windows.FrameworkElement;
            var fce = scopes[i] as global::System.Windows.FrameworkContentElement;
            var app = scopes[i] as global::System.Windows.Application;
            var style = scopes[i] as global::System.Windows.Style;
            var template = scopes[i] as global::System.Windows.FrameworkTemplate;
            if (fe != null) d = fe.Resources;
            else if (fce != null) d = fce.Resources;
            else if (app != null) d = app.Resources;
            else if (style != null) d = style.Resources;
            else if (template != null) d = template.Resources;
            else d = scopes[i] as global::System.Windows.ResourceDictionary;
            if (d != null && d.Contains(key)) { value = d[key]; return true; }
        }
        value = null;
        return false;
    }
}");
        if(ns.Length>0) result.AppendLine("}");
        return result.ToString();
    }

    // ISupportInitialize, like the XAML object writer: BeginInit after construction, EndInit after the properties and
    // children are set and before the object is added to its parent. Direct calls for known types.
    void BeginInit(string v,TypeRef type)
    {
        if(type.Info==null) Line($"__famlBeginInit({v});");
        else if(type.Is("System.ComponentModel.ISupportInitialize")) Line($"((global::System.ComponentModel.ISupportInitialize){v}).BeginInit();");
    }
    void EndInit(string v,TypeRef type)
    {
        if(type.Info==null) Line($"__famlEndInit({v});");
        else if(type.Is("System.ComponentModel.ISupportInitialize")) Line($"((global::System.ComponentModel.ISupportInitialize){v}).EndInit();");
    }

    // Parallel pre-JIT: while the UI thread starts the runtime, the application and its resources, thread-pool threads
    // compile the generated UI construction code of the other FAML classes (windows, user controls) and of their
    // deferred subtrees, so InitializeComponent does not wait for the JIT. Only code is compiled: no WPF object is
    // created off the UI thread. An optimization only (no effect with ReadyToRun code); FAML_WARMUP=0 disables it.
    const string WarmUp = @"    private static void __famlWarmUp()
    {
        if (global::System.Environment.GetEnvironmentVariable(""FAML_WARMUP"") == ""0"") return;
        const global::System.Reflection.BindingFlags all = global::System.Reflection.BindingFlags.DeclaredOnly | global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Static | global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic;
        // The generated UI construction methods of the windows and user controls (and their deferred subtrees) are
        // compiled on thread-pool threads, so the UI thread does not wait for the JIT.
        global::System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                foreach (var type in typeof($APP$).Assembly.GetTypes())
                {
                    // The application itself is skipped: its InitializeComponent is already running on the UI thread, and
                    // pre-compiling it (or its lazy resource builders) competes with that thread (measured slower).
                    if (type == typeof($APP$) || type.GetField(""__famlInitialized"", all) == null) continue;
                    var owners = new global::System.Collections.Generic.List<global::System.Type> { type };
                    owners.AddRange(type.GetNestedTypes(global::System.Reflection.BindingFlags.NonPublic));
                    foreach (var owner in owners)
                        foreach (var method in owner.GetMethods(all))
                        {
                            if (method.IsAbstract || method.ContainsGenericParameters || owner.ContainsGenericParameters) continue;
                            var handle = method.MethodHandle;
                            global::System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { global::System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(handle); } catch (global::System.Exception) { } });
                        }
                }
            }
            catch (global::System.Exception) { }
        });
    }
";
    // faml:Defer: the subtree is built after the first frame (dispatcher Background priority: after layout and
    // rendering, before the application is idle), or at once when its TabItem is selected earlier.
    const string DeferHelper = @"    private static void __famlDefer(global::System.Windows.DependencyObject owner, global::System.Action build) { new __FamlDeferred(owner, build); }
    private sealed class __FamlDeferred
    {
        private readonly global::System.Action _build;
        private readonly global::System.Windows.Controls.TabItem _item;
        private bool _done;
        // FAML_DEFER=0 builds deferred subtrees immediately (diagnostics, A/B measurements).
        private static readonly bool Disabled = global::System.Environment.GetEnvironmentVariable(""FAML_DEFER"") == ""0"";
        public __FamlDeferred(global::System.Windows.DependencyObject owner, global::System.Action build)
        {
            _build = build;
            if (Disabled) { Run(); return; }
            _item = owner as global::System.Windows.Controls.TabItem;
            if (_item != null)
            {
                if (_item.IsSelected) { Run(); return; }
                _item.AddHandler(global::System.Windows.Controls.Primitives.Selector.SelectedEvent, new global::System.Windows.RoutedEventHandler(OnSelected));
            }
            owner.Dispatcher.BeginInvoke(global::System.Windows.Threading.DispatcherPriority.Background, new global::System.Action(Run));
        }
        private void OnSelected(object sender, global::System.Windows.RoutedEventArgs e) { if (e.OriginalSource == _item) Run(); }
        private void Run()
        {
            if (_done) return;
            _done = true;
            if (_item != null) _item.RemoveHandler(global::System.Windows.Controls.Primitives.Selector.SelectedEvent, new global::System.Windows.RoutedEventHandler(OnSelected));
            _build();
        }
    }
";
    // faml:Async on <Application.Resources><ResourceDictionary>. The UI thread installs a lazy dictionary at once (see
    // LazyHelper) and never waits. Meanwhile a background thread, started by Main before the Application object exists,
    // builds the same entries in document order, freezes or seals each one (WPF styles and templates become usable from
    // any thread once sealed, Freezables once frozen) and hands it over by index. A lookup takes the prebuilt entry when
    // it is ready and otherwise builds it on the UI thread; whatever cannot be frozen or sealed is simply not handed
    // over. The background thread also compiles (JIT) the builders the UI thread may still need. FAML_ASYNC=0 disables
    // the prebuilder (the dictionary stays lazy).
    const string AsyncHelper = @"    private static bool __famlResourcesStarted;
    private static void __famlStartResources()
    {
        if (__famlResourcesStarted || global::System.Environment.GetEnvironmentVariable(""FAML_ASYNC"") == ""0"") return;
        __famlResourcesStarted = true;
        var thread = new global::System.Threading.Thread(delegate ()
        {
            try { __famlBuildResources(); }
            catch (global::System.Exception) { }
        });
        thread.IsBackground = true;
        thread.Name = ""FAML resources"";
        thread.SetApartmentState(global::System.Threading.ApartmentState.STA);
        thread.Start();
    }
    private static void __famlOffer(int index, object value)
    {
        try { __famlDetach(value); }
        catch (global::System.Exception) { return; }
        global::System.Threading.Volatile.Write(ref __famlPrebuilt[index], value);
    }
    private static object __famlTakePrebuilt(int index)
    {
        return index < 0 ? null : global::System.Threading.Interlocked.Exchange(ref __famlPrebuilt[index], null);
    }
    private static void __famlDetach(object value)
    {
        var dictionary = value as global::System.Windows.ResourceDictionary;
        if (dictionary != null)
        {
            foreach (var merged in dictionary.MergedDictionaries) __famlDetach(merged);
            foreach (var key in dictionary.Keys) __famlDetach(dictionary[key]);
            return;
        }
        var freezable = value as global::System.Windows.Freezable;
        if (freezable != null) { if (!freezable.IsFrozen) freezable.Freeze(); return; }
        var style = value as global::System.Windows.Style;
        if (style != null)
        {
            // Every value the style carries must be usable from the UI thread too.
            if (style.BasedOn != null) __famlDetach(style.BasedOn);
            __famlDetachSetters(style.Setters);
            foreach (var trigger in style.Triggers) __famlDetachTrigger(trigger);
            __famlDetach(style.Resources);
            style.Seal();
            return;
        }
        var template = value as global::System.Windows.FrameworkTemplate;
        if (template != null)
        {
            __famlDetach(template.Resources);
            var control = template as global::System.Windows.Controls.ControlTemplate;
            if (control != null) foreach (var trigger in control.Triggers) __famlDetachTrigger(trigger);
            var data = template as global::System.Windows.DataTemplate;
            if (data != null) foreach (var trigger in data.Triggers) __famlDetachTrigger(trigger);
            template.Seal();
            return;
        }
        var owned = value as global::System.Windows.Threading.DispatcherObject;
        if (owned != null && owned.Dispatcher != null) throw new global::System.NotSupportedException(""faml:Async resources must be Freezables, styles or templates."");
    }
    private static void __famlDetachSetters(global::System.Windows.SetterBaseCollection setters)
    {
        foreach (var setterBase in setters)
        {
            var setter = setterBase as global::System.Windows.Setter;
            if (setter != null) { if (setter.Value != null) __famlDetach(setter.Value); }
            else throw new global::System.NotSupportedException(setterBase.GetType().Name);   // EventSetter: bound to an instance
        }
    }
    private static void __famlDetachTrigger(global::System.Windows.TriggerBase trigger)
    {
        var t = trigger as global::System.Windows.Trigger;
        var dt = trigger as global::System.Windows.DataTrigger;
        var mt = trigger as global::System.Windows.MultiTrigger;
        var mdt = trigger as global::System.Windows.MultiDataTrigger;
        if (t != null) __famlDetachSetters(t.Setters);
        else if (dt != null) __famlDetachSetters(dt.Setters);
        else if (mt != null) __famlDetachSetters(mt.Setters);
        else if (mdt != null) __famlDetachSetters(mdt.Setters);
        foreach (var action in trigger.EnterActions) __famlDetachAction(action);
        foreach (var action in trigger.ExitActions) __famlDetachAction(action);
        var et = trigger as global::System.Windows.EventTrigger;
        if (et != null) foreach (var action in et.Actions) __famlDetachAction(action);
    }
    private static void __famlDetachAction(global::System.Windows.TriggerAction action)
    {
        var begin = action as global::System.Windows.Media.Animation.BeginStoryboard;
        if (begin != null) { if (begin.Storyboard != null) begin.Storyboard.Freeze(); return; }
        if (!(action is global::System.Windows.Media.Animation.ControllableStoryboardAction)) throw new global::System.NotSupportedException(action.GetType().Name);
    }
";
    // Template factory initializer: FrameworkElementFactory sets dependency properties only, so the rest of a
    // template element (collections such as Grid.ColumnDefinitions, Resources, CLR properties and events) is
    // compiled into a delegate stored in an attached property of the factory. WPF applies it to each instance the
    // template creates, and the property-changed callback runs the delegate on that instance.
    const string InitHelper = @"    private static readonly global::System.Windows.DependencyProperty __famlInitProperty = global::System.Windows.DependencyProperty.RegisterAttached(
        ""__famlInit"", typeof(global::System.Action<global::System.Windows.DependencyObject>), typeof($CLASS$),
        new global::System.Windows.PropertyMetadata(null, __famlInitChanged));
    private static void __famlInitChanged(global::System.Windows.DependencyObject instance, global::System.Windows.DependencyPropertyChangedEventArgs e)
    {
        var init = e.NewValue as global::System.Action<global::System.Windows.DependencyObject>;
        if (init != null) init(instance);
    }
";
    // Lazy resources. XAML defers each resource until its first lookup (BAML deferrable content) and then parses it;
    // FAML compiles each resource into its own method and runs it on first lookup through the public
    // ResourceDictionary.OnGettingValue hook, which also caches the created value. Unused resources cost nothing, the
    // application starts without building every style and template, and the methods are small enough for the
    // parallel pre-JIT. Entries with names (x:Name fields) and faml:Async dictionaries are built at once.
    const string LazyHelper = @"    private sealed class __FamlResources : global::System.Windows.ResourceDictionary
    {
        protected override void OnGettingValue(object key, ref object value, out bool canCache)
        {
            var lazy = value as __FamlLazy;
            if (lazy == null) { base.OnGettingValue(key, ref value, out canCache); return; }   // also BAML entries of merged Source dictionaries
            value = lazy.Create();
            canCache = true;
        }
    }
    private sealed class __FamlLazy
    {
        private readonly global::System.Func<object> _create;
        private readonly int _prebuilt;
        public __FamlLazy(global::System.Func<object> create) : this(-1, create) { }
        public __FamlLazy(int prebuilt, global::System.Func<object> create) { _prebuilt = prebuilt; _create = create; }
        public object Create()
        {
            if (_prebuilt < 0) return _create();
            var value = __famlPrebuiltEntry(_prebuilt);
            if (value != null) return value;
            value = _create();
            __famlSettle(value);
            return value;
        }
    }
";
    // Standalone: a template Track that accepts its Thumb (WPF's template factory adds children through IAddChild).
    const string TrackHelper = @"    private sealed class __FamlTrack : global::System.Windows.Controls.Primitives.Track, global::System.Windows.Markup.IAddChild
    {
        void global::System.Windows.Markup.IAddChild.AddChild(object value)
        {
            var thumb = value as global::System.Windows.Controls.Primitives.Thumb;
            if (thumb == null || Thumb != null) throw new global::System.InvalidOperationException(""A template Track supports one Thumb child."");
            Thumb = thumb;
        }
        void global::System.Windows.Markup.IAddChild.AddText(string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) throw new global::System.InvalidOperationException(""Text is not supported inside a template Track."");
        }
    }
";
    // Literals for types the build does not know (types of the project being compiled): converted at run time.
    const string RuntimeConvertHelper = @"    // The property and its type are bound by the C# compiler through the getter lambda, which is never invoked.
    private static T __famlLiteral<T>(global::System.Func<T> property, string text) { return (T)__famlConvert(typeof(T), text, null); }
    private static object __famlPropertyValue(global::System.Windows.DependencyProperty property, string text) { return __famlConvert(property.PropertyType, text, property); }
    private static object __famlConvert(global::System.Type type, string text, global::System.Windows.DependencyProperty property)
    {
        if (type == typeof(string) || type == typeof(object)) return text;
        type = global::System.Nullable.GetUnderlyingType(type) ?? type;
        string value = text.Trim();
        if (type.IsEnum) return global::System.Enum.Parse(type, value, true);
        if (type == typeof(bool)) return bool.Parse(value);
        if (type == typeof(int)) return int.Parse(value, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture);
        if (type == typeof(double))
        {
            double number;
            if (string.Equals(value, ""Auto"", global::System.StringComparison.OrdinalIgnoreCase)) return double.NaN;
            if (double.TryParse(value, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out number)) return number;
        }
        global::System.ComponentModel.TypeConverter converter = null;
        if (property != null)
        {
            var descriptor = global::System.ComponentModel.TypeDescriptor.GetProperties(property.OwnerType)[property.Name];
            if (descriptor != null && descriptor.PropertyType == type && descriptor.Converter.CanConvertFrom(typeof(string))) converter = descriptor.Converter;
        }
        if (converter == null) converter = global::System.ComponentModel.TypeDescriptor.GetConverter(type);
        if (!converter.CanConvertFrom(typeof(string))) throw new global::System.NotSupportedException(""FAML cannot convert '"" + text + ""' to "" + type.FullName + ""."");
        return converter.ConvertFromInvariantString(text);
    }
";
    static bool AsyncResources(XElement e)
    {
        var a=e.Attribute(XName.Get("Async",FamlDirectives));
        if(a==null) return false;
        if(bool.TryParse(a.Value,out bool d)) return d;
        throw Err(a,L("faml:Async には True または False を指定してください。", "faml:Async must be True or False."));
    }
    static bool Deferred(XElement e)
    {
        var a=e.Attribute(XName.Get("Defer",FamlDirectives));
        if(a==null) return false;
        if(bool.TryParse(a.Value,out bool d)) return d;
        throw Err(a,L("faml:Defer には True または False を指定してください。", "faml:Defer must be True or False."));
    }
    void EmitDeferred(string owner, string assignment, XElement child, TypeRef? target)
    {
        usesDefer=true;
        Line($"__famlDefer({owner}, () =>");
        Line("{");
        string cv=Obj(child,target,false);
        Line(string.Format(CultureInfo.InvariantCulture,assignment,cv));
        Line("});");
    }

    // ---- Types -------------------------------------------------------------------------------------------------

    TypeRef Type(XName n, XObject at)
    {
        string local=n.LocalName; if(!Ident(local)) throw Err(at,L($"型名 '{local}' が不正です。", $"Invalid type name '{local}'."));
        string nspace=n.NamespaceName;
        string? assembly=null;
        if(nspace==P) return types.FindInXmlns(P,local) is { } wpf ? TypeRef.Of(wpf) : throw Err(at,L($"WPF の型 '{local}' が見つかりません。", $"Unknown WPF type '{local}'."));
        if(nspace=="urn:faml:this-namespace") nspace=ns;
        else if(nspace.StartsWith("urn:faml:assembly:",StringComparison.Ordinal)) nspace=nspace[18..];
        else if(nspace.StartsWith("clr-namespace:",StringComparison.Ordinal))
        {
            var segments=nspace[14..].Split(';');
            nspace=segments[0];
            foreach(var s in segments.Skip(1)) if(s.StartsWith("assembly=",StringComparison.Ordinal)) assembly=s[9..].Trim();
        }
        else if(nspace.Length!=0 && nspace!=X)
        {
            // Any XML namespace a referenced assembly maps with [XmlnsDefinition] (control libraries).
            return types.FindInXmlns(nspace,local) is { } mapped ? TypeRef.Of(mapped) : throw Err(at,L($"型 '{local}' は XML 名前空間 '{nspace}' に定義されていません。", $"Type '{local}' is not defined in XML namespace '{nspace}'."));
        }
        else throw Err(at,L($"XML 名前空間 '{nspace}' には対応していません。", $"Unsupported XML namespace '{nspace}'."));
        if(nspace.Length!=0 && nspace.Split('.').Any(p=>!Ident(p))) throw Err(at,L($"CLR 名前空間 '{nspace}' が不正です。", $"Invalid CLR namespace '{nspace}'."));
        // assembly= names the assembly (mscorlib for System types in XAML written for .NET Framework): types are
        // looked up there first and then by namespace, since .NET forwards them to other assemblies.
        var info=types.Find(nspace,local,assembly) ?? types.Find(nspace,local,null);
        return info!=null ? TypeRef.Of(info) : new TypeRef("global::"+(nspace.Length==0?"":nspace+".")+local,null);
    }
    TypeRef ResolveType(string s, XElement at)
    {
        s=s.Trim();
        if(s.StartsWith("{x:Type ",StringComparison.Ordinal)&&s.EndsWith('}')) s=s[8..^1].Trim();
        var parts=s.Split(':');
        if(parts.Length>2 || parts.Any(p=>p.Trim().Length==0)) throw Err(at,L($"型 '{s}' が不正です。", $"Invalid type '{s}'."));
        XNamespace? n=parts.Length==2?at.GetNamespaceOfPrefix(parts[0]):at.GetDefaultNamespace();
        if(n==null) throw Err(at,L($"'{s}' のプレフィックスが定義されていません。", $"Unknown prefix in '{s}'."));
        return Type(n+parts[^1],at);
    }

    // ---- Members -----------------------------------------------------------------------------------------------

    // A property or event of a known type: CLR property (with its dependency property, when there is one), attached
    // property (static SetX/GetX), or event (routed when a static XEvent field exists).
    Member? ResolveMember(TypeRef element, TypeRef? attachedOwner, string name, XObject at)
    {
        if(attachedOwner!=null && !(element.Info!=null && attachedOwner.Info!=null && element.Info.Is(attachedOwner.Info) && attachedOwner.Info.Property(name)!=null))
        {
            var owner=attachedOwner.Info;
            if(owner==null) return null;
            var set=owner.StaticMethod("Set"+name,2);
            var get=owner.StaticMethod("Get"+name,1);
            var valueType=set?.Parameters[1] ?? get?.ReturnType;
            if(valueType==null)
            {
                // Attached event (Mouse.MouseDown, Validation.Error): AddXHandler.
                var add=owner.StaticMethod("Add"+name+"Handler",2);
                if(add!=null && owner.StaticFieldOwner(name+"Event") is { } eventOwner)
                    return new Member(name,add.Parameters[1],null,null,owner,new FamlEvent(name,add.Parameters[1],owner),$"{eventOwner.CSharp}.{name}Event",false);
                throw Err(at,L($"'{owner.FullName}' に添付プロパティ '{name}' がありません。", $"'{owner.FullName}' has no attachable property '{name}'."));
            }
            string? dp=owner.StaticFieldOwner(name+"Property") is { } o ? $"{o.CSharp}.{name}Property" : null;
            return new Member(name,valueType,get?.Converter,dp,owner,null,null,set!=null);
        }
        var type=(attachedOwner ?? element).Info;
        if(type==null) return null;
        if(type.Event(name) is { } ev)
        {
            string? routed=type.StaticFieldOwner(name+"Event") is { } ro ? $"{ro.CSharp}.{name}Event" : null;
            return new Member(name,ev.HandlerType,null,null,null,ev,routed,false);
        }
        if(type.Property(name) is { } p)
        {
            string? dp=type.StaticFieldOwner(name+"Property") is { } o ? $"{o.CSharp}.{name}Property" : null;
            return new Member(name,p.Type,p.Converter,dp,null,null,null,p.CanWrite);
        }
        throw Err(at,L($"'{type.FullName}' にプロパティまたはイベント '{name}' がありません。", $"'{type.FullName}' has no property or event '{name}'."));
    }

    // A dependency property named in markup (Setter.Property, Trigger.Property, TemplateBinding): "Owner.Name" or a
    // name of the context type (the style or template target, or the TargetName element). Returns the field and the
    // property's value type (null when the owner is not known to the build).
    (string Dp, FamlType? ValueType, string? Converter) DependencyProperty(string s, XObject at, TypeRef? context)
    {
        s=s.Trim();
        var i=s.LastIndexOf('.');
        TypeRef owner;
        string name=s[(i+1)..];
        if(!Ident(name)) throw Err(at,L($"プロパティ '{s}' が不正です。", $"Invalid property '{s}'."));
        if(i>=0) owner=ResolveType(s[..i],at as XElement ?? (at as XAttribute)?.Parent ?? throw Err(at,L("プロパティが不正です。", "Invalid property.")));
        else owner=context ?? throw Err(at,L($"'{s}' の依存関係プロパティの所有者を特定できません。", $"Cannot determine dependency property owner for '{s}'."));
        if(owner.Info==null) return ($"{owner.Name}.{name}Property",null,null);
        var field=owner.Info.StaticFieldOwner(name+"Property") ?? throw Err(at,L($"'{owner.Info.FullName}' に依存関係プロパティ '{name}' がありません。", $"'{owner.Info.FullName}' has no dependency property '{name}'."));
        if(owner.Info.Property(name) is { } p) return ($"{field.CSharp}.{name}Property",p.Type,p.Converter);
        var get=owner.Info.StaticMethod("Get"+name,1);
        return ($"{field.CSharp}.{name}Property",get?.ReturnType,get?.Converter);
    }

    // A routed event named in markup (EventTrigger.RoutedEvent, EventSetter.Event): "Owner.Name" or a name of the context type.
    string RoutedEventField(string s, XElement at, TypeRef? context)
    {
        s=s.Trim();
        var i=s.LastIndexOf('.');
        string name=s[(i+1)..];
        if(!Ident(name)) throw Err(at,L($"ルーティング イベント '{s}' が不正です。", $"Invalid routed event '{s}'."));
        var owner=i>=0 ? ResolveType(s[..i],at) : context ?? throw Err(at,L($"'{s}' のルーティング イベントの所有者を特定できません。", $"Cannot determine routed event owner for '{s}'."));
        if(owner.Info==null) return $"{owner.Name}.{name}Event";
        var field=owner.Info.StaticFieldOwner(name+"Event") ?? throw Err(at,L($"'{owner.Info.FullName}' にルーティング イベント '{name}' がありません。", $"'{owner.Info.FullName}' has no routed event '{name}'."));
        return $"{field.CSharp}.{name}Event";
    }

    string StaticMember(string s, XElement at)
    {
        var i=s.LastIndexOf('.');
        if(i<=0) throw Err(at,L($"x:Static のメンバー '{s}' が不正です。", $"Invalid x:Static member '{s}'."));
        var owner=ResolveType(s[..i],at); string member=s[(i+1)..];
        if(!Ident(member)) throw Err(at,L($"x:Static のメンバー '{s}' が不正です。", $"Invalid x:Static member '{s}'."));
        if(owner.Info!=null && owner.Info.StaticPropertyOwner(member)==null && owner.Info.StaticFieldOwner(member)==null)
            throw Err(at,L($"'{owner.Info.FullName}' に静的メンバー '{member}' がありません。", $"'{owner.Info.FullName}' has no static member '{member}'."));
        return owner.Name+"."+member;
    }

    // ---- Values ------------------------------------------------------------------------------------------------

    string Resource(string key, XElement at) => (inAsync ? "__famlFindAsyncResource(" : "__famlFindResource(")+KeyExpression(key,at)+", "+string.Join(", ",scopes)+")";
    // The key of {StaticResource key} / {DynamicResource key}: text, ResourceKey=text, {x:Type T} or {x:Static Owner.Member}.
    string KeyExpression(string key, XElement at)
    {
        key=key.Trim();
        var named=Regex.Match(key,@"^ResourceKey\s*=\s*(?<k>.+)$",RegexOptions.Singleline);
        if(named.Success) key=named.Groups["k"].Value.Trim();
        if(Markup(key,"x:Type") is { } type) return $"typeof({ResolveType(type,at).Name})";
        if(Markup(key,"x:Static") is { } member) return StaticMember(member,at);
        if(key.StartsWith('{')) throw Err(at,L($"リソース キー '{key}' には対応していません。", $"Unsupported resource key '{key}'."));
        return Lit(key);
    }
    static string? Markup(string s,string kind)
    {
        s=s.Trim(); string prefix="{"+kind+" ";
        return s.StartsWith(prefix,StringComparison.Ordinal)&&s.EndsWith('}') ? s[prefix.Length..^1].Trim() : null;
    }

    // The C# value of an attribute for a target of the given type (null: not known to the build), or null when the
    // value is a markup form the caller handles (Binding, DynamicResource, TemplateBinding, StaticResource).
    string? Value(string text, FamlType? type, string? converter, string prop, XElement e, TypeRef? context, bool typedResource)
    {
        if(text.Trim()=="{x:Null}") return "null";
        if(Markup(text,"x:Static") is { } member) return StaticMember(member,e);
        if(Markup(text,"x:Type") is { } typeName) return $"typeof({ResolveType(typeName,e).Name})";
        if(Markup(text,"StaticResource") is { } key) return typedResource && type!=null && type.FullName!="System.Object" ? $"(({type.CSharp}){Resource(key,e)})" : Resource(key,e);
        if(text.TrimStart().StartsWith("{}",StringComparison.Ordinal)) text=text.TrimStart()[2..];
        else if(text.TrimStart().StartsWith('{') && text.TrimEnd().EndsWith('}')) throw Err(e,L($"マークアップ拡張 '{text}' には対応していません。", $"Unsupported markup extension '{text}'."));
        if(type==null) return null;
        try
        {
            switch(type.FullName)
            {
                case "System.Windows.DependencyProperty": return DependencyProperty(text,e,context).Dp;
                case "System.Windows.RoutedEvent": return RoutedEventField(text,e,context);
                case "System.Type": return $"typeof({ResolveType(text,e).Name})";
            }
            bool uriContext=context?.Info?.Is("System.Windows.Markup.IUriContext")==true || Type(e.Name,e).Info?.Is("System.Windows.Markup.IUriContext")==true;
            return WpfValues.Convert(types,type,converter,text,prop,baseUri,uriContext);
        }
        catch(FamlException ex) when (!ex.Message.StartsWith("line ",StringComparison.Ordinal)) { throw Err(e,ex.Message); }
    }

    // ---- Objects -----------------------------------------------------------------------------------------------

    string Obj(XElement e, TypeRef? target=null, bool template=false)
    {
        var type=Type(e.Name,e); string v=Tmp(), local=e.Name.LocalName;
        bool isTemplate=type.Is("System.Windows.FrameworkTemplate") || type.Info==null && local is "ControlTemplate" or "DataTemplate" or "ItemsPanelTemplate";
        if(template && isTemplate) template=false;
        if(template)
        {
            if(type.Info!=null && !type.Info.Is("System.Windows.FrameworkElement") && !type.Info.Is("System.Windows.FrameworkContentElement"))
                throw Err(e,L($"'{type.Info.FullName}' はテンプレートの要素にできません (FrameworkElement または FrameworkContentElement が必要です)。", $"'{type.Info.FullName}' cannot be a template element (FrameworkElement or FrameworkContentElement required)."));
            var name=(string?)e.Attribute(XName.Get("Name",X)) ?? (string?)e.Attribute("Name");
            bool track = local == "Track" && e.Name.NamespaceName == P;
            usesTrack |= track && Standalone;
            string factoryType = track ? (Standalone ? "__FamlTrack" : "global::WPFExtension.FAMLFramework.FamlTrack") : type.Name;
            Line($"var {v} = new global::System.Windows.FrameworkElementFactory(typeof({factoryType}){(name==null?"":", "+Lit(name))});");
            Attributes(e,v,type,target,true);
            Children(e,v,type,target,true);
            if(inits.Remove(v,out var init))
            {
                usesInit=true;
                Line($"{v}.SetValue(__famlInitProperty, new global::System.Action<global::System.Windows.DependencyObject>({init.parameter} =>");
                Line("{");
                Line($"var {init.instance} = ({type.Name}){init.parameter};");
                code.Append(init.body);
                Line("}));");
            }
            return v;
        }
        // A style or template without TargetType names its properties with their owners (Control.Background).
        if((local=="Style" || isTemplate) && e.Attribute("TargetType") is { } targetType) target=ResolveType(targetType.Value,e);
        else if(local=="Style") target=null;
        // Text content: <sys:Double x:Key="Size">12</sys:Double>, <sys:String>text</sys:String>. Whitespace is
        // normalized as XAML does (trimmed, runs collapsed to one space) unless xml:space="preserve" applies.
        string? text=e.Nodes().OfType<XText>().Any(t=>!string.IsNullOrWhiteSpace(t.Value)) && !e.Elements().Any() ? string.Concat(e.Nodes().OfType<XText>().Select(t=>t.Value)) : null;
        if(text!=null && !PreserveSpace(e)) text=Regex.Replace(text.Trim(),@"\s+"," ");
        if(text!=null && type.Info!=null && (type.Info.IsValueType || type.Info.FullName=="System.String" || type.Info.Converter!=null))
        {
            if(e.Attributes().Any(a=>!a.IsNamespaceDeclaration && !(a.Name.NamespaceName==X && a.Name.LocalName=="Key") && !Ignorable(a.Name.Namespace) && a.Name.Namespace!=XNamespace.Xml))
                throw Err(e,L("テキスト内容を持つ要素には、x:Key 以外の属性を指定できません。", "An element with text content takes no attributes other than x:Key."));
            string literal=Value(text,type.Info,null,local,e,target,false) ?? throw Err(e,L("テキスト内容が不正です。", "Invalid text content."));
            Line($"{type.Name} {v} = {literal};");
            return v;
        }
        if(type.Info is { } info)
        {
            if(info.IsAbstract || info.IsInterface) throw Err(e,L($"'{info.FullName}' は抽象型のため作成できません。", $"'{info.FullName}' is abstract and cannot be created."));
            if(!info.HasPublicDefaultConstructor) throw Err(e,L($"'{info.FullName}' にはパラメーターなしの public コンストラクターがありません。", $"'{info.FullName}' has no public parameterless constructor."));
        }
        // A dictionary loaded from Source (BAML) stays a plain ResourceDictionary.
        if(type.Info?.FullName=="System.Windows.ResourceDictionary" && LazyContext && e.Attribute("Source")==null)
        {
            Line($"var {v} = new __FamlResources();");
            lazyDictionaries.Add(v); usesLazy=true;
        }
        else Line($"var {v} = new {type.Name}();");
        BeginInit(v,type);
        scopes.Add(v);
        Attributes(e,v,type,target,false);
        Children(e,v,type,target,false);
        scopes.RemoveAt(scopes.Count-1);
        EndInit(v,type);
        if (isTemplate) Line($"{v}.Seal();");
        return v;
    }

    // Emits code that must run on each instance a template factory creates (see InitHelper); `emit` receives the
    // instance variable. Inside, the element is an ordinary object (factory=false).
    void InInit(string factory, XObject at, Action<string> emit)
    {
        if(!inits.TryGetValue(factory,out var init)) inits[factory]=init=(new StringBuilder(),Tmp(),Tmp());
        var saved=code; code=init.body;
        scopes.Add(init.instance); initDepth++;
        try { emit(init.instance); }
        finally { initDepth--; scopes.RemoveAt(scopes.Count-1); code=saved; }
    }

    void Attributes(XElement e,string v,TypeRef type,TypeRef? target,bool template,bool root=false)
    {
        var local=e.Name.LocalName;
        // Setter, Trigger, Condition: Property names a dependency property and Value takes that property's type.
        bool propertyValue=type.Info!=null ? type.Info.Property("Property")?.Type.FullName=="System.Windows.DependencyProperty" && type.Info.Property("Value") is not null
            : local is "Setter" or "Trigger" or "Condition";
        if(propertyValue && e.Attribute("Property") is { } pa)
        {
            var context=target;
            if(((string?)e.Attribute("TargetName") ?? (string?)e.Attribute("SourceName")) is { } targetName && TemplateElement(e,targetName) is { } named) context=Type(named.Name,named);
            var (dp,valueType,converter)=DependencyProperty(pa.Value,pa,context);
            Line($"{v}.Property = {dp};");
            if(e.Attribute("Value") is { } val)
            {
                string valueExpr;
                if(Markup(val.Value,"DynamicResource") is { } dyn) valueExpr="new global::System.Windows.DynamicResourceExtension("+KeyExpression(dyn,e)+")";
                else if(BindingExpression(val.Value,val) is { } binding) valueExpr=binding;
                else if(Value(val.Value,valueType,converter,pa.Value.Split('.').Last(),e,context,false) is { } value) valueExpr=value;
                else
                {
                    // Owner not known to the build (a type of this project): converted at run time with the property's type.
                    usesRuntimeConvert=true;
                    valueExpr=$"__famlPropertyValue({dp}, {Lit(val.Value.Replace("@@","@",StringComparison.Ordinal))})";
                }
                Line($"{v}.Value = {valueExpr};");
            }
        }
        foreach(var a in e.Attributes())
        {
            if(a.IsNamespaceDeclaration||Ignorable(a.Name.Namespace)) continue;
            if(a.Name.Namespace==XNamespace.Xml)
            {
                // xml:space only affects text content; xml:lang is FrameworkElement.Language, as in XAML.
                if(a.Name.LocalName=="lang" && (type.Is("System.Windows.FrameworkElement") || type.Is("System.Windows.FrameworkContentElement")))
                {
                    string language=$"global::System.Windows.Markup.XmlLanguage.GetLanguage({Lit(a.Value)})";
                    if(template) Line($"{v}.SetValue(global::System.Windows.FrameworkElement.LanguageProperty, {language});");
                    else Line($"{v}.Language = {language};");
                }
                continue;
            }
            if(a.Name.NamespaceName==FamlDirectives)
            {
                if(a.Name.LocalName=="Startup" && root && local=="Application") { StartupType(a,v); continue; }
                if(a.Name.LocalName is not ("Defer" or "Async" or "Main")) throw Err(a,L($"FAML ディレクティブ '{a.Name.LocalName}' は定義されていません。", $"Unknown FAML directive '{a.Name.LocalName}'."));
                continue;   // handled where the element is attached to its parent
            }
            var prop=a.Name.LocalName;
            if(a.Name.NamespaceName==X)
            {
                if(prop is "Class" or "ClassModifier" && root) continue;
                if(prop=="FieldModifier" && (e.Attribute(XName.Get("Name",X))!=null || e.Attribute("Name")!=null)) continue;
                if(prop=="Key" && KeyAllowed(e)) continue;
                if(prop=="Name") { Name(a,v,type,template); continue; }
                throw Err(a,L($"x:{prop} ディレクティブには対応していません。", $"Unsupported x:{prop} directive."));
            }
            // Name is the x:Name of types that declare it as their runtime name ([RuntimeNameProperty]: FrameworkElement,
            // FrameworkContentElement, Timeline, ...); elsewhere it is an ordinary property.
            if(prop=="Name" && a.Name.NamespaceName.Length==0 && (type.Info==null || type.Info.RuntimeNameProperty=="Name")) { Name(a,v,type,template); continue; }
            if(propertyValue && e.Attribute("Property")!=null && prop is "Property" or "Value") continue;
            if(prop=="Handler" && a.Name.NamespaceName.Length==0 && type.Is("System.Windows.EventSetter")) { EventSetterHandler(a,v,target); continue; }
            if(local=="Application" && prop=="StartupUri")
            {
                if(!Regex.IsMatch(a.Value,@"^[A-Za-z_][A-Za-z0-9_]*\.xaml$",RegexOptions.CultureInvariant)) throw Err(a,L("StartupUri には同じフォルダーの XAML のクラス名 (MainWindow.xaml など) を指定してください。", "StartupUri must be a same-directory XAML class name (e.g. MainWindow.xaml)."));
                string startup=a.Value[..^5];
                Line($"{v}.Startup += (__famlSender, __famlArgs) => {{ var window = new global::{(ns.Length==0?"":ns+".")}{startup}(); {v}.MainWindow = window; window.Show(); }};");
                continue;
            }
            TypeRef? attachedOwner=null; string pname=prop;
            if(prop.Contains('.'))
            {
                var p=prop.Split('.'); if(p.Length!=2||p.Any(x=>!Ident(x))) throw Err(a,L("添付プロパティが不正です。", "Invalid attached property."));
                var ownerNs=a.Name.NamespaceName.Length==0 ? e.GetDefaultNamespace() : a.Name.Namespace;
                attachedOwner=Type(ownerNs+p[0],a); pname=p[1];
            }
            else if(a.Name.NamespaceName.Length!=0) throw Err(a,L($"属性 '{a.Name}' には対応していません。", $"Unsupported attribute '{a.Name}'."));
            if(!Ident(pname)) throw Err(a,L("プロパティ名が不正です。", "Invalid property name."));
            var member=ResolveMember(type,attachedOwner,pname,a);
            if(member!=null) SetMember(a,v,type,member,target,template);
            else LegacyAttribute(a,v,type,attachedOwner,pname,target,template);
        }
    }

    // <EventSetter Event="Click" Handler="OnClick"/>: a delegate of the routed event's handler type, bound to this instance.
    void EventSetterHandler(XAttribute a,string v,TypeRef? target)
    {
        var e=a.Parent!;
        string handler=a.Value.Trim();
        if(!Ident(handler)) throw Err(a,L("イベント ハンドラーが不正です。", "Invalid event handler."));
        if(inAsync) throw Err(a,L("faml:Async のリソースではイベント ハンドラーを使えません (インスタンスなしで構築するため)。", "Event handlers are not supported in faml:Async resources (they are built without an instance)."));
        string ev=((string?)e.Attribute("Event") ?? throw Err(e,L("EventSetter には Event が必要です。", "EventSetter requires Event."))).Trim();
        int dot=ev.LastIndexOf('.');
        var owner=dot>=0 ? ResolveType(ev[..dot],e) : target ?? throw Err(e,L($"'{ev}' のルーティング イベントの所有者を特定できません。", $"Cannot determine routed event owner for '{ev}'."));
        string name=ev[(dot+1)..];
        FamlType? handlerInfo=owner.Info?.Event(name)?.HandlerType ?? owner.Info?.StaticMethod("Add"+name+"Handler",2)?.Parameters[1];
        string handlerType=handlerInfo?.CSharp
            ?? (owner.Info==null ? "global::System.Windows.RoutedEventHandler" : throw Err(a,L($"'{owner.Info.FullName}' にルーティング イベント '{name}' がありません。", $"'{owner.Info.FullName}' has no routed event '{name}'.")));
        handlers.Add((handler,handlerInfo));
        Line($"{v}.Handler = new {handlerType}(this.{handler});");
    }

    static bool PreserveSpace(XElement e)
    {
        for(var x=e; x!=null; x=x.Parent)
            if(x.Attribute(XNamespace.Xml+"space") is { } a) return a.Value=="preserve";
        return false;
    }

    // x:Key belongs to the items of a dictionary: a ResourceDictionary, X.Resources, or a dictionary-typed property element.
    bool KeyAllowed(XElement e)
    {
        var p=e.Parent;
        if(p==null) return false;
        if(p.Name.LocalName.Contains('.')) return PropertyElementIsDictionary(p);
        var t=Type(p.Name,p);
        return t.Info?.Collection==FamlCollection.Dictionary || t.Info==null && p.Name.LocalName=="ResourceDictionary";
    }

    bool PropertyElementIsDictionary(XElement propertyElement)
    {
        var parts=propertyElement.Name.LocalName.Split('.');
        if(parts.Length!=2 || propertyElement.Parent==null) return false;
        if(parts[1]=="Resources") return true;
        var parent=Type(propertyElement.Parent.Name,propertyElement.Parent);
        return parent.Info?.Property(parts[1])?.Type.Collection==FamlCollection.Dictionary;
    }

    // The element named `name` in the template that contains `e` (for Setter/Trigger TargetName).
    static XElement? TemplateElement(XElement e,string name)
    {
        var template=e.Ancestors().FirstOrDefault(x=>x.Name.LocalName is "ControlTemplate" or "DataTemplate" or "HierarchicalDataTemplate" or "ItemsPanelTemplate");
        return template?.Descendants().FirstOrDefault(x=>((string?)x.Attribute(XName.Get("Name",X)) ?? (string?)x.Attribute("Name"))==name);
    }

    // Assigns an attribute to a property or event resolved from metadata.
    void SetMember(XAttribute a,string v,TypeRef type,Member m,TypeRef? target,bool template)
    {
        var e=a.Parent!;
        string text=a.Value;
        bool attached=m.AttachedOwner!=null;
        if(m.IsEvent)
        {
            if(!Ident(text.Trim())) throw Err(a,L("イベント ハンドラーが不正です。", "Invalid event handler."));
            if(inAsync) throw Err(a,L("faml:Async のリソースではイベント ハンドラーを使えません (インスタンスなしで構築するため)。", "Event handlers are not supported in faml:Async resources (they are built without an instance)."));
            string handler=$"new {m.Event!.HandlerType.CSharp}(this.{text.Trim()})";
            handlers.Add((text.Trim(),m.Event!.HandlerType));
            if(template)
            {
                if(m.RoutedEvent!=null) Line($"{v}.AddHandler({m.RoutedEvent}, {handler});");
                else InInit(v,a,i=>Line($"{i}.{m.Name} += {handler};"));
            }
            else if(attached) Line($"{m.AttachedOwner!.CSharp}.Add{m.Name}Handler({v}, {handler});");
            else Line($"{v}.{m.Name} += {handler};");
            return;
        }
        if(BindingExpression(text,a) is { } binding)
        {
            if(m.Dp!=null)
            {
                if(template) Line($"{v}.SetBinding({m.Dp}, {binding});");
                else Line($"global::System.Windows.Data.BindingOperations.SetBinding({v}, {m.Dp}, {binding});");
            }
            // A CLR property of type BindingBase (DataGridBoundColumn.Binding, GridViewColumn.DisplayMemberBinding)
            // receives the Binding object itself, as XAML does for a markup extension on a non-dependency property.
            else if(m.Type.Is("System.Windows.Data.BindingBase") && m.CanWrite && !attached)
            {
                if(template) InInit(v,a,i=>Line($"{i}.{m.Name} = {binding};"));
                else Line($"{v}.{m.Name} = {binding};");
            }
            else throw Err(a,L($"Binding には依存関係プロパティが必要です。'{m.Name}' は依存関係プロパティではありません。", $"Binding requires a dependency property; '{m.Name}' is not one."));
            return;
        }
        if(Markup(text,"DynamicResource") is { } dyn)
        {
            if(m.Dp==null) throw Err(a,L($"DynamicResource には依存関係プロパティが必要です。'{m.Name}' は依存関係プロパティではありません。", $"DynamicResource requires a dependency property; '{m.Name}' is not one."));
            if(template) Line($"{v}.SetResourceReference({m.Dp}, {KeyExpression(dyn,e)});");
            else if(type.Is("System.Windows.FrameworkElement") || type.Is("System.Windows.FrameworkContentElement")) Line($"{v}.SetResourceReference({m.Dp}, {KeyExpression(dyn,e)});");
            else throw Err(a,L("DynamicResource には FrameworkElement または FrameworkContentElement が必要です。", "DynamicResource requires a FrameworkElement or FrameworkContentElement."));
            return;
        }
        if(Markup(text,"TemplateBinding") is { } tb)
        {
            if(!template) throw Err(a,L("TemplateBinding はテンプレートの中でだけ使えます。", "TemplateBinding requires a template."));
            if(m.Dp==null) throw Err(a,L($"TemplateBinding には依存関係プロパティが必要です。'{m.Name}' は依存関係プロパティではありません。", $"TemplateBinding requires a dependency property; '{m.Name}' is not one."));
            Line($"{v}.SetValue({m.Dp}, new global::System.Windows.TemplateBindingExtension({DependencyProperty(tb,a,target).Dp}));");
            return;
        }
        bool viaDp=m.Dp!=null && (template || Markup(text,"StaticResource")!=null);
        string value=Value(text,m.Type,m.Converter,m.Name,e,target,!viaDp) ?? throw Err(a,L("値が不正です。", "Invalid value."));
        if(viaDp) { Line($"{v}.SetValue({m.Dp}, {value});"); return; }
        if(template) { InInit(v,a,i=>Assign(a,i,m,value)); return; }
        Assign(a,v,m,value);
    }

    void Assign(XObject at,string v,Member m,string value)
    {
        if(m.AttachedOwner!=null)
        {
            if(!m.CanWrite) throw Err(at,L($"添付プロパティ '{m.AttachedOwner.Name}.{m.Name}' には setter がありません。", $"Attached property '{m.AttachedOwner.Name}.{m.Name}' has no setter."));
            Line($"{m.AttachedOwner.CSharp}.Set{m.Name}({v}, {value});");
        }
        else if(m.CanWrite) Line($"{v}.{m.Name} = {value};");
        else if(m.Dp!=null) Line($"{v}.SetValue({m.Dp}, {value});");
        else throw Err(at,L($"プロパティ '{m.Name}' は読み取り専用です。", $"Property '{m.Name}' is read-only."));
    }

    // FAML 1.x attribute compilation for elements whose type the build does not know (types of the project being
    // compiled): the C# compiler binds the members, and literals are converted at run time.
    void LegacyAttribute(XAttribute a,string v,TypeRef type,TypeRef? attachedOwner,string pname,TypeRef? target,bool template)
    {
        var actualOwner=(attachedOwner??type).Name;
        if(IsEvent(pname))
        {
            if(template || attachedOwner!=null || !Ident(a.Value)) throw Err(a,L("イベント ハンドラーが不正です。", "Invalid event handler."));
            handlers.Add((a.Value,null));
            Line($"{v}.{pname} += this.{a.Value};"); return;
        }
        string? binding=BindingExpression(a.Value,a);
        string? dyn=Markup(a.Value,"DynamicResource");
        string? stat=Markup(a.Value,"StaticResource");
        string? tb=Markup(a.Value,"TemplateBinding");
        string dp=actualOwner+"."+pname+"Property";
        if(binding!=null)
        {
            if(!template && attachedOwner==null && pname.EndsWith("Binding",StringComparison.Ordinal)) Line($"{v}.{pname} = {binding};");
            else if(template) Line($"{v}.SetBinding({dp}, {binding});");
            else Line($"global::System.Windows.Data.BindingOperations.SetBinding({v}, {dp}, {binding});");
            return;
        }
        if(dyn!=null) { Line($"{v}.SetResourceReference({dp}, {KeyExpression(dyn,a.Parent!)});"); return; }
        if(tb!=null)
        {
            if(!template) throw Err(a,L("TemplateBinding はテンプレートの中でだけ使えます。", "TemplateBinding requires a template."));
            Line($"{v}.SetValue({dp}, new global::System.Windows.TemplateBindingExtension({DependencyProperty(tb,a,target).Dp}));"); return;
        }
        if(stat!=null) { Line($"{v}.SetValue({dp}, {Resource(stat,a.Parent!)});"); return; }
        string? known=Value(a.Value,null,null,pname,a.Parent!,target,false);
        string value;
        if(known!=null) value=known;
        else
        {
            usesRuntimeConvert=true;
            string text=a.Value.Replace("@@","@",StringComparison.Ordinal);
            value = template ? $"__famlPropertyValue({dp}, {Lit(text)})"
                : attachedOwner!=null ? $"__famlLiteral(() => {actualOwner}.Get{pname}({v}), {Lit(text)})"
                : $"__famlLiteral(() => {v}.{pname}, {Lit(text)})";
        }
        if(template) Line($"{v}.SetValue({dp}, {value});");
        else if(attachedOwner!=null) Line($"{actualOwner}.Set{pname}({v}, {value});");
        else Line($"{v}.{pname} = {value};");
    }
    // Events of unknown types are recognized by name; the C# compiler then verifies them.
    static bool IsEvent(string prop)=>prop is "Loaded" or "Unloaded" or "Initialized" or "StateChanged" or "Closing" or "Closed" or "Activated" or "Deactivated" or "ContentRendered"
        or "LayoutUpdated" or "Click" or "Checked" or "Unchecked" or "Indeterminate" or "Toggled" or "Expanded" or "Collapsed" or "Opened" or "Scroll"
        or "PreviewKeyDown" or "KeyDown" or "PreviewKeyUp" or "KeyUp" or "PreviewTextInput" or "TextInput"
        or "MouseDown" or "MouseUp" or "MouseMove" or "MouseEnter" or "MouseLeave" or "MouseWheel" or "MouseDoubleClick" or "MouseLeftButtonDown" or "MouseLeftButtonUp" or "MouseRightButtonDown" or "MouseRightButtonUp"
        or "PreviewMouseDown" or "PreviewMouseUp" or "PreviewMouseMove" or "PreviewMouseWheel" or "PreviewMouseLeftButtonDown" or "PreviewMouseLeftButtonUp"
        or "GotFocus" or "LostFocus" or "GotKeyboardFocus" or "LostKeyboardFocus" or "DragEnter" or "DragOver" or "DragLeave" or "Drop"
        or "NavigationStarting" or "ContentLoading"
        || System.Text.RegularExpressions.Regex.IsMatch(prop, @"^[A-Z]\w*(Changed|Completed|Received|Requested|Starting|Started|Opening|Closing)$");

    void Name(XAttribute a,string v,TypeRef type,bool template)
    {
        if(!Ident(a.Value)) throw Err(a,L("名前が不正です。", "Invalid name."));
        if(template) return; // Passed to FrameworkElementFactory constructor, which creates the template namescope.
        bool setName=type.Info==null || type.Info.Property("Name") is { CanWrite: true, Type.FullName: "System.String" };
        // Inside a template instance initializer the name belongs to each instance (no field, no root registration).
        if(initDepth>0) { if(setName) Line($"{v}.Name = {Lit(a.Value)};"); return; }
        if(inAsync) throw Err(a,L("faml:Async のリソースでは x:Name を使えません (UI スレッド以外で構築するため)。", "x:Name is not supported in faml:Async resources (they are built off the UI thread)."));
        if(!names.Add(a.Value)) throw Err(a,L("名前が重複しています。", "Duplicate name."));
        fields.Add((type.Name,a.Value,a.Parent!.Attribute(XName.Get("FieldModifier",X)) is { } modifier ? AccessModifier(modifier,true) : "internal"));
        if(setName) Line($"{v}.Name = {Lit(a.Value)};");
        Line($"this.{a.Value} = {v};");
        if(rootNameScope) Line($"this.RegisterName({Lit(a.Value)}, {v});");
    }

    // x:ClassModifier / x:FieldModifier values: the C# modifiers and their Visual Basic spellings, as in XAML.
    static string AccessModifier(XAttribute a,bool field)
    {
        string value=Regex.Replace(a.Value.Trim(),@"\s+"," ").ToLowerInvariant();
        string? modifier=value switch
        {
            "public" => "public",
            "internal" or "friend" or "assembly" => "internal",
            "private" when field => "private",
            "protected" when field => "protected",
            "protected internal" or "protected friend" when field => "protected internal",
            "private protected" when field => "private protected",
            _ => null,
        };
        return modifier ?? throw Err(a,L($"x:{a.Name.LocalName} の値 '{a.Value}' には対応していません。", $"Unsupported x:{a.Name.LocalName} '{a.Value}'."));
    }

    // faml:Startup="Namespace.Class" on an Application root (the upgrade of a StartupUri; the class may be FAML or XAML):
    // at startup the class is created; a Window is shown (and becomes MainWindow if none is set), any other root
    // (a Page, a UserControl) is shown in a NavigationWindow, as StartupUri does.
    void StartupType(XAttribute a,string v)
    {
        string name=a.Value.Trim();
        if(name.Split('.').Any(p=>!Ident(p))) throw Err(a,L("faml:Startup にはクラス名 (名前空間.クラス) を指定してください。", "faml:Startup must be a class name (Namespace.Class)."));
        Line($"{v}.Startup += (__famlSender, __famlArgs) => {{ object root = new global::{name}(); if (root is global::System.Windows.Window window) {{ if ({v}.MainWindow == null) {v}.MainWindow = window; window.Show(); }} else {{ var navigation = new global::System.Windows.Navigation.NavigationWindow(); if ({v}.MainWindow == null) {v}.MainWindow = navigation; navigation.Show(); navigation.Navigate(root); }} }};");
    }

    // {Binding ...} or @!Binding(...)!: every Binding option, with nested markup ({StaticResource}, {x:Static}, {x:Type},
    // {x:Null}, {RelativeSource ...}), quoted values ('a, b') and the {} escape (StringFormat={}{0:N2}). FAML also
    // accepts ':' between an option and its value.
    string? BindingExpression(string value,XObject at)
    {
        string? args=null;
        string trimmed=value.Trim();
        if(trimmed.StartsWith("@!Binding(",StringComparison.Ordinal)&&trimmed.EndsWith(")!",StringComparison.Ordinal)) args=trimmed[10..^2];
        else if(trimmed=="{Binding}") args="";
        else if(Markup(trimmed,"Binding") is { } inner) args=inner;
        else if(trimmed.StartsWith("@!",StringComparison.Ordinal)) throw Err(at,L("Binding の式が不正です。", "Invalid Binding expression."));
        if(args==null) return null;
        var element=at as XElement ?? at.Parent ?? throw Err(at,L("Binding の式が不正です。", "Invalid Binding expression."));
        string path=""; var settings=new List<string>();
        const string Data="global::System.Windows.Data.";
        foreach(string p in SplitArguments(args,at))
        {
            int idx=OptionSeparator(p);
            if(idx<0) { if(path.Length!=0) throw Err(at,L("Binding のパスが複数あります。", "Multiple Binding paths.")); path=Unquote(p); continue; }
            string key=p[..idx].Trim(), val=p[(idx+1)..].Trim();
            switch(key)
            {
                case "Path": if(path.Length!=0) throw Err(at,L("Binding のパスが複数あります。", "Multiple Binding paths.")); path=Unquote(val); break;
                case "Mode": settings.Add("Mode = "+EnumOption(val,"BindingMode",["OneWay","TwoWay","OneTime","OneWayToSource","Default"],at)); break;
                case "UpdateSourceTrigger": settings.Add("UpdateSourceTrigger = "+EnumOption(val,"UpdateSourceTrigger",["PropertyChanged","LostFocus","Explicit","Default"],at)); break;
                case "ElementName": if(!Regex.IsMatch(val,@"^[A-Za-z_][\w.]*$")) throw Err(at,L("ElementName が不正です。", "Invalid ElementName.")); settings.Add("ElementName = "+Lit(val)); break;
                case "RelativeSource": settings.Add("RelativeSource = "+RelativeSourceExpression(val,element)); break;
                case "Source": settings.Add("Source = "+OptionValue(val,element,null)); break;
                case "Converter": settings.Add("Converter = "+OptionValue(val,element,"global::System.Windows.Data.IValueConverter",literal:false)); break;
                case "ConverterParameter": settings.Add("ConverterParameter = "+OptionValue(val,element,null)); break;
                case "ConverterCulture": settings.Add("ConverterCulture = global::System.Globalization.CultureInfo.GetCultureInfo("+Lit(Unquote(val))+")"); break;
                case "StringFormat": settings.Add("StringFormat = "+Lit(Unquote(val))); break;
                case "FallbackValue": settings.Add("FallbackValue = "+OptionValue(val,element,null)); break;
                case "TargetNullValue": settings.Add("TargetNullValue = "+OptionValue(val,element,null)); break;
                case "XPath": settings.Add("XPath = "+Lit(Unquote(val))); break;
                case "BindingGroupName": settings.Add("BindingGroupName = "+Lit(Unquote(val))); break;
                case "Delay": settings.Add("Delay = "+(int.TryParse(val,NumberStyles.Integer,CultureInfo.InvariantCulture,out int delay) && delay>=0 ? delay.ToString(CultureInfo.InvariantCulture) : throw Err(at,L("Binding の Delay が不正です。", "Invalid Binding Delay.")))); break;
                case "IsAsync" or "NotifyOnSourceUpdated" or "NotifyOnTargetUpdated" or "NotifyOnValidationError" or "ValidatesOnDataErrors"
                    or "ValidatesOnExceptions" or "ValidatesOnNotifyDataErrors" or "BindsDirectlyToSource":
                    settings.Add(key+" = "+(bool.TryParse(val,out bool flag) ? (flag ? "true" : "false") : throw Err(at,L($"Binding の {key} には True または False を指定してください。", $"Binding {key} must be True or False.")))); break;
                default: throw Err(at,L("Binding のオプション '"+key+"' には対応していません。", "Unsupported Binding option '"+key+"'."));
            }
        }
        string expr="new "+Data+"Binding("+(path.Length==0?"":Lit(path))+")";
        if(settings.Count>0) expr+=" { "+string.Join(", ",settings)+" }";
        return expr;
    }
    static string EnumOption(string value,string type,string[] names,XObject at) =>
        names.Contains(value) ? "global::System.Windows.Data."+type+"."+value : throw Err(at,L($"Binding の {(type=="BindingMode" ? "Mode" : type)} '{value}' が不正です。", $"Invalid Binding {(type=="BindingMode" ? "Mode" : type)} '{value}'."));
    // Top-level comma-separated arguments: commas inside {...}, (...), [...] or '...' do not separate.
    static List<string> SplitArguments(string args,XObject at)
    {
        var result=new List<string>(); int depth=0, start=0; bool quoted=false;
        for(int i=0;i<args.Length;i++)
        {
            char c=args[i];
            if(quoted) { if(c=='\\' && i+1<args.Length) i++; else if(c=='\'') quoted=false; continue; }
            if(c=='\'') quoted=true;
            else if(c is '{' or '(' or '[') depth++;
            else if(c is '}' or ')' or ']') { if(--depth<0) throw Err(at,L("Binding の式の括弧または引用符が対応していません。", "Unbalanced Binding expression.")); }
            else if(c==',' && depth==0) { result.Add(args[start..i].Trim()); start=i+1; }
        }
        if(depth!=0 || quoted) throw Err(at,L("Binding の式の括弧または引用符が対応していません。", "Unbalanced Binding expression."));
        result.Add(args[start..].Trim());
        return result.Where(x=>x.Length>0).ToList();
    }
    // The '=' or ':' after an option name (none in a positional path such as "(local:Owner.Property)").
    static int OptionSeparator(string part)
    {
        var m=Regex.Match(part,@"^\s*[A-Za-z_]\w*\s*[=:]");
        return m.Success ? m.Length-1 : -1;
    }
    // 'quoted text' (backslash escapes), the {} escape, or the text itself.
    static string Unquote(string value)
    {
        value=value.Trim();
        if(value.Length>=2 && value[0]=='\'' && value[^1]=='\'') return Regex.Replace(value[1..^1],@"\\(.)","$1");
        return value.StartsWith("{}",StringComparison.Ordinal) ? value[2..] : value;
    }
    // A Binding option value: {x:Null}, {StaticResource k}, {DynamicResource} (not allowed), {x:Static M}, {x:Type T}, or text.
    string OptionValue(string value,XElement at,string? cast,bool literal=true)
    {
        string v=value.Trim();
        if(v=="{x:Null}") return "null";
        if(Markup(v,"StaticResource") is { } key) return cast!=null ? $"(({cast}){Resource(key,at)})" : Resource(key,at);
        if(Markup(v,"x:Static") is { } member) return StaticMember(member,at);
        if(Markup(v,"x:Type") is { } type) return $"typeof({ResolveType(type,at).Name})";
        if(v.StartsWith('{') && !v.StartsWith("{}",StringComparison.Ordinal)) throw Err(at,L($"Binding のオプションの値 '{v}' には対応していません。", $"Unsupported Binding option value '{v}'."));
        if(!literal) throw Err(at,L($"Binding のオプションの値 '{v}' には {{StaticResource}} または {{x:Static}} が必要です。", $"Binding option value '{v}' requires {{StaticResource}} or {{x:Static}}."));
        return Lit(Unquote(v));
    }
    // RelativeSource:Self / TemplatedParent / PreviousData, or {RelativeSource Mode, AncestorType=T, AncestorLevel=n}.
    string RelativeSourceExpression(string value,XElement at)
    {
        string v=value.Trim();
        string inner=Markup(v,"RelativeSource") ?? (v=="{RelativeSource}" ? "" : v);
        string? mode=null, ancestorType=null, level=null;
        foreach(var part in SplitArguments(inner,at))
        {
            int idx=OptionSeparator(part);
            if(idx<0) { mode=part.Trim(); continue; }
            string key=part[..idx].Trim(), val=part[(idx+1)..].Trim();
            if(key=="Mode") mode=val;
            else if(key=="AncestorType") ancestorType=$"typeof({ResolveType(val,at).Name})";
            else if(key=="AncestorLevel") level=int.TryParse(val,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n) && n>0 ? n.ToString(CultureInfo.InvariantCulture) : throw Err(at,L("AncestorLevel が不正です。", "Invalid AncestorLevel."));
            else throw Err(at,L($"RelativeSource のオプション '{key}' には対応していません。", $"Unsupported RelativeSource option '{key}'."));
        }
        mode??=ancestorType!=null ? "FindAncestor" : throw Err(at,L("RelativeSource にはモードが必要です。", "RelativeSource requires a mode."));
        const string R="global::System.Windows.Data.RelativeSource";
        if(mode is "Self" or "TemplatedParent" or "PreviousData" && ancestorType==null && level==null) return R+"."+mode;
        if(mode!="FindAncestor" || ancestorType==null) throw Err(at,L("RelativeSource が不正です。", "Invalid RelativeSource."));
        return $"new {R}(global::System.Windows.Data.RelativeSourceMode.FindAncestor) {{ AncestorType = {ancestorType}{(level!=null ? ", AncestorLevel = "+level : "")} }}";
    }

    // ---- Children ----------------------------------------------------------------------------------------------

    void Children(XElement parent,string v,TypeRef type,TypeRef? target,bool factory)
    {
        var assigned=new HashSet<string>(parent.Attributes().Where(a=>!a.IsNamespaceDeclaration && a.Name.NamespaceName.Length==0).Select(a=>a.Name.LocalName),StringComparer.Ordinal);
        bool textValue=type.Info!=null && !factory && !parent.Elements().Any() && (type.Info.IsValueType || type.Info.FullName=="System.String" || type.Info.Converter!=null);
        foreach(var node in parent.Nodes())
        {
            if(node is XText text)
            {
                if(textValue || string.IsNullOrWhiteSpace(text.Value) && !InlineContent(type)) continue;
                ContentText(parent,text,v,type,target,factory,assigned);
                continue;
            }
            if(node is not XElement child || Ignorable(child.Name.Namespace)) continue;
            var name=child.Name.LocalName;
            if(name.Contains('.')) { PropertyElement(parent,child,v,type,target,factory,assigned); continue; }
            if(type.Is("System.Windows.FrameworkTemplate") || type.Info==null && parent.Name.LocalName is "ControlTemplate" or "DataTemplate" or "ItemsPanelTemplate")
            {
                if(!assigned.Add("VisualTree")) throw Err(child,L("テンプレートのルート要素は 1 つにしてください。", "A template requires one root."));
                string f=Obj(child,target,true); Line($"{v}.VisualTree = {f};"); continue;
            }
            if(type.Info?.Collection==FamlCollection.Dictionary || type.Info==null && parent.Name.LocalName=="ResourceDictionary")
            {
                if(factory) throw Err(child,L("テンプレートの要素では Resources を使えません。", "Resources in template factory elements are not supported."));
                if(lazyDictionaries.Contains(v) && LazyEntry(child)) { AddLazy(v,child,target,parent==asyncRoot && asyncEntries.TryGetValue(child,out int index) ? index : -1); continue; }
                if(inAsync && parent==asyncRoot && asyncEntries.TryGetValue(child,out int offered))
                {
                    // Background prebuild: an entry that fails (it needs a resource from outside the dictionary, ...) is
                    // left to the UI thread's lazy builder; the following entries are still prebuilt.
                    Line("try");
                    Line("{");
                    string pv=Obj(child,target,false);
                    Line($"{v}.Add({ResourceKey(child)}, {pv});");
                    Line($"__famlOffer({offered}, {pv});");
                    Line("}");
                    Line("catch (global::System.Exception) { }");
                    continue;
                }
                string rv=Obj(child,target,false);
                Line($"{v}.Add({ResourceKey(child)}, {rv});");
                continue;
            }
            if(factory)
            {
                if(Deferred(child)) throw Err(child,L("faml:Defer は、テンプレートの外で、親の単一の内容 (Content または Child) にだけ指定できます。", "faml:Defer applies to the single content of a parent (Content or Child) outside templates."));
                string fc=Obj(child,target,true); Line($"{v}.AppendChild({fc});"); continue;
            }
            if(type.Info is { } info) Content(parent,child,v,info,target,assigned);
            else LegacyContent(parent,child,v,type,target,assigned);
        }
    }

    // Text content of an element, as XAML reads it: whitespace runs (space, tab, line breaks) become one space and the
    // text is trimmed at the start and end of the content, unless xml:space="preserve" applies. Text alone sets the
    // content property (a TextBlock its Text; an ItemsControl adds the string); in an InlineCollection (TextBlock, Span,
    // Paragraph, ...), where whitespace between inline elements is significant, each run of text becomes a Run, trimmed
    // next to a LineBreak. Like attribute values, @@ is one literal @.
    void ContentText(XElement parent,XText text,string v,TypeRef type,TypeRef? target,bool factory,HashSet<string> assigned)
    {
        var info=type.Info ?? throw Err(text,L("テキスト内容には、ビルドが型を知っている要素が必要です。", "Text content requires an element type known to the build."));
        string cp=info.ContentProperty ?? throw Err(text,L($"'{info.FullName}' にはテキストを受け取る内容プロパティがありません。", $"'{info.FullName}' has no content property for text."));
        var property=info.Property(cp) ?? throw Err(text,L($"'{info.FullName}' の内容プロパティ '{cp}' が見つかりません。", $"Content property '{cp}' of '{info.FullName}' was not found."));
        bool preserve=PreserveSpace(parent), inlines=InlineContent(type);
        var content=parent.Nodes().Where(n=>n is XText || n is XElement c && !Ignorable(c.Name.Namespace) && !c.Name.LocalName.Contains('.')).ToList();
        static string Collapse(string s)=>Regex.Replace(s,"[ \t\r\n]+"," ");
        static string TrimXml(string s,bool start,bool end)=>start&&end ? s.Trim(' ','\t','\r','\n') : start ? s.TrimStart(' ','\t','\r','\n') : end ? s.TrimEnd(' ','\t','\r','\n') : s;
        if(content.All(n=>n is XText))
        {
            // All text of the element (comments may split it) is handled at its first node.
            if(content[0]!=text) return;
            string all=string.Concat(content.Cast<XText>().Select(t=>t.Value));
            if(!preserve) all=Collapse(TrimXml(all,true,true));
            if(all.Length==0) return;
            if(inlines && info.Property("Text") is { CanWrite: true, Type.FullName: "System.String" }) cp="Text";
            else if(inlines)
            {
                if(factory) throw Err(text,L("テンプレートではインライン要素のテキスト内容を使えません。Text を使用してください。", "Text content of an inline element is not supported in templates; use Text."));
                Line($"{v}.{cp}.Add(new global::System.Windows.Documents.Run({Lit(all.Replace("@@","@",StringComparison.Ordinal))}));");
                return;
            }
            else if(property.Type.Collection==FamlCollection.List)
            {
                if(factory || property.Type.FullName!="System.Windows.Controls.ItemCollection") throw Err(text,L($"コレクション '{cp}' のテキスト内容には対応していません。", $"Text content of the collection '{cp}' is not supported."));
                Line($"{v}.{cp}.Add({Lit(all.Replace("@@","@",StringComparison.Ordinal))});");
                return;
            }
            if(!assigned.Add(cp)) throw Err(text,L($"プロパティ '{cp}' が複数回設定されています (属性とテキスト内容)。", $"Property '{cp}' is assigned more than once (an attribute and text content)."));
            var member=ResolveMember(type,null,cp,text) ?? throw Err(text,L($"'{info.FullName}' の内容プロパティ '{cp}' が見つかりません。", $"Content property '{cp}' of '{info.FullName}' was not found."));
            string literal=all.TrimStart().StartsWith('{') ? "{}"+all : all;   // text is never a markup extension
            string value=Value(literal,member.Type,member.Converter,member.Name,parent,target,false) ?? throw Err(text,L("テキスト内容が不正です。", "Invalid text content."));
            if(factory)
            {
                if(member.Dp==null) throw Err(text,L($"テンプレートのテキスト内容には依存関係プロパティが必要です。'{cp}' は依存関係プロパティではありません。", $"Text content in templates requires a dependency property; '{cp}' is not one."));
                Line($"{v}.SetValue({member.Dp}, {value});");
            }
            else Assign(text,v,member,value);
            return;
        }
        if(!inlines)
        {
            if(string.IsNullOrWhiteSpace(text.Value)) return;
            throw Err(text,L("要素と混在するテキストは、インラインの内容 (TextBlock、Span、Paragraph) でだけ使えます。", "Text mixed with elements is supported in inline content (TextBlock, Span, Paragraph) only."));
        }
        if(factory) throw Err(text,L("テンプレートでは、インライン要素と混在するテキストを使えません。", "Text mixed with inline elements is not supported in templates."));
        int index=content.IndexOf(text);
        var previous=index>0 ? content[index-1] : null;
        var next=index+1<content.Count ? content[index+1] : null;
        string run=text.Value;
        if(!preserve)
            run=Collapse(TrimXml(run,previous==null || previous is XElement { Name.LocalName: "LineBreak" },next==null || next is XElement { Name.LocalName: "LineBreak" }));
        if(run.Length==0) return;
        Line($"{v}.{cp}.Add(new global::System.Windows.Documents.Run({Lit(run.Replace("@@","@",StringComparison.Ordinal))}));");
    }

    // The content property is an InlineCollection (whitespace-significant inline content).
    static bool InlineContent(TypeRef type) =>
        type.Info?.ContentProperty is { } cp && type.Info.Property(cp)?.Type.FullName=="System.Windows.Documents.InlineCollection";

    string ResourceKey(XElement child)
    {
        string? key=(string?)child.Attribute(XName.Get("Key",X));
        if(key!=null)
        {
            if(Markup(key,"x:Type") is { } keyType) return $"typeof({ResolveType(keyType,child).Name})";
            if(Markup(key,"x:Static") is { } keyMember) return StaticMember(keyMember,child);
            return Lit(key);
        }
        if(child.Name.LocalName=="Style" && child.Attribute("TargetType") is { } a) return "typeof("+ResolveType(a.Value,child).Name+")";
        if(child.Name.LocalName is "DataTemplate" or "HierarchicalDataTemplate" && child.Attribute("DataType") is { } dt)
            return "new global::System.Windows.DataTemplateKey(typeof("+ResolveType(dt.Value,child).Name+"))";
        throw Err(child,L("リソースには x:Key が必要です (Style では TargetType でも構いません)。", "A resource requires x:Key or Style TargetType."));
    }

    // Lazy creation applies outside faml:Async dictionaries (built off the UI thread, then frozen) and template initializers.
    bool LazyContext => !inAsync && initDepth==0;
    // A resource can be created on first lookup unless it (outside its templates) names elements: those become fields
    // that InitializeComponent assigns.
    static bool LazyEntry(XElement resource) =>
        !resource.DescendantsAndSelf().Any(e => (e.Attribute(XName.Get("Name",X))!=null || e.Attribute("Name")!=null) && !InTemplate(e,resource));
    // Names inside a template belong to the template's own name scope (FrameworkElementFactory names).
    static bool InTemplate(XElement e,XElement root)
    {
        for(var a=e.Parent; a!=null; a=a.Parent)
        {
            if(a.Name.LocalName is "ControlTemplate" or "DataTemplate" or "HierarchicalDataTemplate" or "ItemsPanelTemplate") return true;
            if(a==root) break;
        }
        return false;
    }
    void AddLazy(string dictionary,XElement child,TypeRef? target,int prebuilt=-1)
    {
        usesLazy=true;
        string key=ResourceKey(child);
        Line($"{dictionary}.Add({key}, new __FamlLazy({(prebuilt>=0 ? prebuilt.ToString(CultureInfo.InvariantCulture)+", " : "")}() =>");
        Line("{");
        string value=Obj(child,target,false);
        Line($"return {value};");
        Line("}));");
    }

    // Implicit content of a known type: its [ContentProperty] (a collection receives Add, anything else is assigned
    // once), or IAddChild.
    void Content(XElement parent,XElement child,string v,FamlType info,TypeRef? target,HashSet<string> assigned)
    {
        var cp=info.ContentProperty;
        var property=cp!=null ? info.Property(cp) : null;
        if(property!=null && property.Type.Collection==FamlCollection.List)
        {
            if(Deferred(child)) throw Err(child,L("faml:Defer は親の単一の内容 (Content または Child) にだけ指定できます。コレクションの項目には指定できません。", "faml:Defer applies to the single content of a parent (Content or Child), not to a collection item."));
            string item=Obj(child,target,false);
            Line($"{v}.{cp}.Add({item});");
            return;
        }
        if(property!=null)
        {
            if(!assigned.Add(cp!)) throw Err(child,L($"プロパティ '{cp}' が複数回設定されています (内容の子要素は 1 つだけです)。", $"Property '{cp}' is assigned more than once (one content child is allowed)."));
            if(!property.CanWrite) throw Err(child,L($"'{info.FullName}' の内容プロパティ '{cp}' は読み取り専用です。", $"Content property '{cp}' of '{info.FullName}' is read-only."));
            if(Deferred(child)) { EmitDeferred(v,$"{v}.{cp} = {{0}};",child,target); return; }
            string cv=Obj(child,target,false);
            Line($"{v}.{cp} = {cv};");
            return;
        }
        if(info.Is("System.Windows.Markup.IAddChild"))
        {
            if(Deferred(child)) throw Err(child,L("faml:Defer は親の単一の内容 (Content または Child) にだけ指定できます。", "faml:Defer applies to the single content of a parent (Content or Child)."));
            string cv=Obj(child,target,false);
            Line($"((global::System.Windows.Markup.IAddChild){v}).AddChild({cv});");
            return;
        }
        throw Err(child,L($"'{info.FullName}' は子要素を受け付けません。", $"'{info.FullName}' does not accept child content."));
    }

    void LegacyContent(XElement parent,XElement child,string v,TypeRef type,TypeRef? target,HashSet<string> assigned)
    {
        if(Deferred(child)) throw Err(child,L("faml:Defer には、ビルドが型を知っている親要素が必要です。", "faml:Defer requires a parent type known to the build."));
        // Third-party element of this project: the content model every WPF content container implements (Panel,
        // ContentControl, ItemsControl, Decorator, ...); the C# build and runtime verify the cast.
        string cv=Obj(child,target,false);
        Line($"((global::System.Windows.Markup.IAddChild){v}).AddChild({cv});");
    }

    void PropertyElement(XElement parent,XElement child,string v,TypeRef type,TypeRef? target,bool factory,HashSet<string> assigned)
    {
        var parts=child.Name.LocalName.Split('.'); if(parts.Length!=2||parts.Any(x=>!Ident(x))) throw Err(child,L("プロパティ要素が不正です。", "Invalid property element."));
        string prop=parts[1];
        if(child.Attributes().Any(a=>!a.IsNamespaceDeclaration) || child.Nodes().OfType<XText>().Any(t=>!string.IsNullOrWhiteSpace(t.Value))) throw Err(child,L("プロパティ要素の内容が不正です。", "Invalid property element content."));
        var children=child.Elements().Where(c=>!Ignorable(c.Name.Namespace)).ToArray();
        // Owner: the element's own type (or a base type: <FrameworkElement.Resources>), or an attached property owner.
        TypeRef? attachedOwner=null;
        if(parts[0]!=parent.Name.LocalName)
        {
            var owner=Type(child.Name.Namespace+parts[0],child);
            if(!(type.Info!=null && owner.Info!=null && type.Info.Is(owner.Info))) attachedOwner=owner;
            if(attachedOwner!=null && attachedOwner.Info==null && type.Info==null) throw Err(child,L($"プロパティ要素の所有者 '{parts[0]}' が '{parent.Name.LocalName}' と一致しません。", $"Property element owner '{parts[0]}' does not match '{parent.Name.LocalName}'."));
        }
        var member=ResolveMember(type,attachedOwner,prop,child);
        bool resources=prop=="Resources" && attachedOwner==null;
        // <X.Resources><ResourceDictionary>...</ResourceDictionary></X.Resources> replaces the dictionary, as in XAML.
        if(resources && children.Length==1 && children[0].Name.LocalName=="ResourceDictionary" && children[0].Attribute(XName.Get("Key",X))==null)
        {
            if(AsyncResources(children[0]))
            {
                if(factory || v!=rootVar||!rootIsApplication||asyncResources) throw Err(children[0],L("faml:Async は Application.Resources の ResourceDictionary にだけ指定できます。", "faml:Async applies to the ResourceDictionary of Application.Resources."));
                asyncRoot=children[0];
                foreach(var entry in children[0].Elements().Where(c=>!Ignorable(c.Name.Namespace) && !c.Name.LocalName.Contains('.'))) asyncEntries[entry]=asyncEntries.Count;
                // The background prebuilder: a static method that builds every entry and offers it (see AsyncHelper).
                var savedCode=code; var savedScopes=scopes.ToList();
                code=new StringBuilder(); scopes.Clear(); inAsync=true;
                Obj(children[0],target,false);
                inAsync=false; var body=code; code=savedCode; scopes.Clear(); scopes.AddRange(savedScopes);
                members.Append("    private static void __famlBuildResources()\n    {\n").Append(body).Append("    }\n");
                asyncBody=body.ToString();
                asyncResources=true;
                // The UI thread: the same dictionary, lazy, taking prebuilt entries when they are ready.
                string lazyDictionary=Obj(children[0],target,false);
                Line($"{v}.Resources = {lazyDictionary};");
                return;
            }
            if(factory) { InInit(v,child,i=>{ string d=Obj(children[0],target,false); Line($"{i}.Resources = {d};"); }); return; }
            string dict=Obj(children[0],target,false);
            Line($"{v}.Resources = {dict};");
            return;
        }
        if(member==null) { LegacyPropertyElement(parent,child,v,type,attachedOwner,prop,children,target,factory,assigned); return; }
        if(member.IsEvent) throw Err(child,L($"'{prop}' はイベントです。属性で指定してください。", $"'{prop}' is an event; use an attribute."));
        var collection=member.Type.Collection;
        bool replaces=children.Length==1 && member.CanWrite && Type(children[0].Name,children[0]).Info is { } ct && ct.Is(member.Type);
        if(collection!=FamlCollection.None && !replaces)
        {
            if(children.Any(Deferred)) throw Err(children.First(Deferred),L("faml:Defer は、テンプレートの外で、単一の値のプロパティ (Content、Child など) にだけ指定できます。", "faml:Defer applies to a single-valued property outside templates (such as Content or Child)."));
            void Fill(string target0)
            {
                string list=member.AttachedOwner!=null ? $"{member.AttachedOwner.CSharp}.Get{prop}({target0})" : $"{target0}.{prop}";
                // X.Resources with entries: a lazy dictionary replaces the element's default one.
                bool lazy=resources && member.CanWrite && member.Type.FullName=="System.Windows.ResourceDictionary" && LazyContext && children.Any(LazyEntry);
                if(lazy)
                {
                    // Entries the element already has (from a base class constructor) stay visible through a merged dictionary.
                    string previous=Tmp();
                    Line($"var {previous} = {list};");
                    Line($"{list} = new __FamlResources();");
                    Line($"if ({previous} != null && ({previous}.Count > 0 || {previous}.MergedDictionaries.Count > 0)) {list}.MergedDictionaries.Add({previous});");
                    usesLazy=true;
                }
                foreach(var obj in children)
                {
                    if(lazy && LazyEntry(obj)) { AddLazy(list,obj,target); continue; }
                    string cv=Obj(obj,target,false);
                    if(collection==FamlCollection.Dictionary) Line($"{list}.Add({ResourceKey(obj)}, {cv});");
                    else Line($"{list}.Add({cv});");
                }
            }
            if(factory) InInit(v,child,Fill); else Fill(v);
            return;
        }
        if(children.Length!=1) throw Err(child,L("単一の値のプロパティ要素には、子要素を 1 つだけ指定してください。", "A scalar property element requires exactly one child."));
        if(!assigned.Add(prop)) throw Err(child,L($"プロパティ '{prop}' が複数回設定されています。", $"Property '{prop}' is assigned more than once."));
        var obj0=children[0];
        if(Deferred(obj0))
        {
            if(factory||member.AttachedOwner!=null||!member.CanWrite) throw Err(obj0,L("faml:Defer は、テンプレートの外で、単一の値のプロパティ (Content、Child など) にだけ指定できます。", "faml:Defer applies to a single-valued property outside templates (such as Content or Child)."));
            EmitDeferred(v,$"{v}.{prop} = {{0}};",obj0,target);
            return;
        }
        if(factory && parent.Name.LocalName == "Track" && prop == "Thumb")
        {
            string thumb = Obj(obj0, target, true);
            Line($"{v}.AppendChild({thumb});");
            return;
        }
        // A template factory shares one value among all instances: only values that can be shared (styles, templates,
        // Freezables without bindings or resource references, value types); elements and other objects are created per
        // instance by the initializer.
        if(factory && member.Dp!=null && Shareable(obj0))
        {
            string fv=Obj(obj0,target,false);
            Line($"{v}.SetValue({member.Dp}, {fv});");
            return;
        }
        if(factory) { InInit(v,child,i=>{ string cv=Obj(obj0,target,false); Assign(child,i,member,cv); }); return; }
        string value=Obj(obj0,target,false);
        Assign(child,v,member,value);
    }

    bool Shareable(XElement obj)
    {
        var t=Type(obj.Name,obj).Info;
        if(t==null) return false;
        if(t.Is("System.Windows.Style") || t.Is("System.Windows.FrameworkTemplate") || t.IsValueType || t.FullName=="System.String") return true;
        if(!t.Is("System.Windows.Freezable")) return false;
        bool Dynamic(string value)=>FamlSyntax.IsExpression(value) && Markup(value,"StaticResource")==null && Markup(value,"x:Static")==null && Markup(value,"x:Type")==null && value.Trim()!="{x:Null}";
        return !obj.DescendantsAndSelf().Any(x=>x.Attributes().Any(a=>!a.IsNamespaceDeclaration && Dynamic(a.Value)) || x.Name.LocalName is "Binding" or "MultiBinding" || x.Attribute(XName.Get("Name",X))!=null);
    }

    // FAML 1.x property elements for elements whose type the build does not know.
    void LegacyPropertyElement(XElement parent,XElement child,string v,TypeRef type,TypeRef? attachedOwner,string prop,XElement[] children,TypeRef? target,bool factory,HashSet<string> assigned)
    {
        bool collection=prop is "RowDefinitions" or "ColumnDefinitions" or "Children" or "Items" or "Inlines" or "GradientStops" or "Triggers" or "Setters" or "MergedDictionaries" or "Columns" or "InputBindings";
        bool resources=prop=="Resources";
        if(!resources&&!collection&&children.Length!=1) throw Err(child,L("単一の値のプロパティ要素には、子要素を 1 つだけ指定してください。", "A scalar property element requires exactly one child."));
        if(!resources&&!collection&&!assigned.Add(prop)) throw Err(child,L($"プロパティ '{prop}' が複数回設定されています。", $"Property '{prop}' is assigned more than once."));
        foreach(var obj in children)
        {
            if(Deferred(obj)) throw Err(obj,L("faml:Defer には、ビルドが型を知っている親要素が必要です。", "faml:Defer requires a parent type known to the build."));
            if(factory) throw Err(obj,L("テンプレートの要素のプロパティ要素には、ビルドが型を知っている要素が必要です。", "Property elements of template elements require a type known to the build."));
            string cv=Obj(obj,target,false);
            if(resources) Line($"{v}.Resources.Add({ResourceKey(obj)}, {cv});");
            else if(collection) Line($"{v}.{prop}.Add({cv});");
            else if(attachedOwner!=null) Line($"{attachedOwner.Name}.Set{prop}({v}, {cv});");
            else Line($"{v}.{prop} = {cv};");
        }
    }
}
