using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using static FamlText;

FamlText.Utf8WhenRedirected();
return X2CC.Converter.Run(args);

namespace X2CC
{
    /// <summary>
    /// X2CC, the XAML to C# Converter: WPF XAML files (or every Page and ApplicationDefinition item of a C# WPF project)
    /// become C# partial classes whose InitializeComponent builds the same object tree with WPF API calls, resolved at
    /// conversion time from the reference assemblies. The output needs WPF only (no BAML, no XAML parsing at run time,
    /// no FAML library); it replaces the XAML in the project, next to the unchanged code-behind.
    /// </summary>
    static class Converter
    {
        const string P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        const string X = "http://schemas.microsoft.com/winfx/2006/xaml";
        const string Marker = "// X2CC (XAML to C# Converter): generated from ";

        static string Usage => L(
            "使い方: x2cc <ファイル.xaml>... [--output <ディレクトリ>] [--reference <アセンブリ.dll>]... [--references <一覧.txt>] [--assembly <名前>] [--no-main] [--force] [--language ja|en]\n"
            + "        x2cc --project <プロジェクト.csproj> [--output <ディレクトリ>] [--configuration <名前>] [--framework <TFM>] [--force] [--language ja|en]\n"
            + "  XAML (x:Class を持つ Window、UserControl、Application など) を、同じオブジェクト ツリーを WPF の API で構築する C# の partial クラス (<名前>.g.cs) に変換します。\n"
            + "  --output     出力先 (既定: ファイルは XAML と同じフォルダー、プロジェクトは <プロジェクトのフォルダー>.x2cc)\n"
            + "  --reference  型の解決に使う参照アセンブリ (既定: インストール済みの WPF)。--references は 1 行に 1 つのパスを書いたファイル\n"
            + "  --assembly   相対的な画像やリソースの URI の基準になるアセンブリ名 (pack://application:,,,/<名前>;component/)\n"
            + "  --no-main    Application のルートに Main を生成しません (XAML の ApplicationDefinition 以外の Application と同じ)\n"
            + "  --project    プロジェクトの Page と ApplicationDefinition をすべて変換します (参照、アセンブリ名、StartupUri はプロジェクトから)\n"
            + "  --force      X2CC が生成したものでない既存の出力ファイルも上書きします",
            "Usage: x2cc <file.xaml>... [--output <directory>] [--reference <assembly.dll>]... [--references <list.txt>] [--assembly <name>] [--no-main] [--force] [--language ja|en]\n"
            + "       x2cc --project <project.csproj> [--output <directory>] [--configuration <name>] [--framework <TFM>] [--force] [--language ja|en]\n"
            + "  Converts XAML (Window, UserControl, Application, ... with x:Class) to C# partial classes (<Name>.g.cs) that build the same object tree with WPF API calls.\n"
            + "  --output     output directory (default: a file's own folder; for a project, <project folder>.x2cc)\n"
            + "  --reference  a reference assembly for type resolution (default: the installed WPF); --references: a file with one path per line\n"
            + "  --assembly   the assembly name relative image and resource URIs resolve against (pack://application:,,,/<name>;component/)\n"
            + "  --no-main    no Main for an Application root (as XAML does for an Application that is not the ApplicationDefinition)\n"
            + "  --project    converts every Page and ApplicationDefinition of the project (references, assembly name and StartupUri from the project)\n"
            + "  --force      also overwrites existing output files that X2CC did not generate");

        sealed class Input
        {
            public required string FullPath, ProjectPath;   // ProjectPath: the path in the project (folder of the base URI, output name)
            public bool ApplicationDefinition;
            public XDocument? Document;
            public string Text = "";
            public string? Class, Output, Failure, Note, StartupClass;
        }

        public static int Run(string[] args)
        {
            try
            {
                for (int i = args.Length - 2; i >= 0; i--)
                    if (args[i] == "--language") { FamlText.Set(args[i + 1]); args = args.Take(i).Concat(args.Skip(i + 2)).ToArray(); }
                if (args.Length == 0 || args.Contains("--help") || args.Contains("-h")) { Console.WriteLine(Usage); return args.Length == 0 ? 2 : 0; }
                var files = new List<string>();
                var references = new List<string>();
                string? output = null, assembly = null, project = null, configuration = null, framework = null;
                bool noMain = false, force = false;
                for (int i = 0; i < args.Length; i++)
                {
                    string Value() => i + 1 < args.Length ? args[++i] : throw new UsageException(L("値がありません: ", "Missing value for ") + args[i]);
                    switch (args[i])
                    {
                        case "--output" or "-o": output = Value(); break;
                        case "--reference" or "-r": references.Add(Path.GetFullPath(Value())); break;
                        case "--references":
                            string list = Value();
                            references.AddRange(File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => Path.GetFullPath(l)));
                            break;
                        case "--assembly": assembly = Value(); break;
                        case "--project": project = Path.GetFullPath(Value()); break;
                        case "--configuration": configuration = Value(); break;
                        case "--framework": framework = Value(); break;
                        case "--no-main": noMain = true; break;
                        case "--force": force = true; break;
                        default:
                            if (args[i].StartsWith("-", StringComparison.Ordinal)) throw new UsageException(L("不明な引数です: ", "Unknown argument: ") + args[i]);
                            files.Add(Path.GetFullPath(args[i]));
                            break;
                    }
                }
                List<Input> inputs;
                string outputRoot;
                if (project != null)
                {
                    if (files.Count > 0 || references.Count > 0 || assembly != null || noMain) throw new UsageException(L("--project にはファイル、--reference、--assembly、--no-main を指定できません (プロジェクトから決まります)。", "--project takes no files, --reference, --assembly or --no-main (they come from the project)."));
                    (inputs, references, assembly) = Evaluate(project, configuration, framework);
                    outputRoot = Path.GetFullPath(output ?? Portable.TrimEndingSeparator(Path.GetDirectoryName(project)!) + ".x2cc");
                }
                else
                {
                    if (files.Count == 0) throw new UsageException(L("変換する XAML ファイルを指定してください。", "No XAML file to convert."));
                    if (configuration != null || framework != null) throw new UsageException(L("--configuration と --framework は --project と組み合わせて使います。", "--configuration and --framework go with --project."));
                    inputs = files.Select(f => new Input { FullPath = f, ProjectPath = Path.GetFileName(f) }).ToList();
                    outputRoot = output != null ? Path.GetFullPath(output) : "";
                }
                return Convert(inputs, references, assembly, outputRoot, noMain, force, project != null);
            }
            catch (UsageException ex) { Console.Error.WriteLine("x2cc: " + ex.Message); Console.Error.WriteLine(Usage); return 2; }
            catch (ConversionException ex) { Console.Error.WriteLine("x2cc: error X2CC001: " + ex.Message); return 1; }
        }

        static int Convert(List<Input> inputs, List<string> references, string? assembly, string outputRoot, bool noMain, bool force, bool projectMode)
        {
            // 1. Read the files and decide what each becomes.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in inputs)
            {
                if (!seen.Add(input.FullPath)) { input.Failure = L("複数回指定されています", "given more than once"); continue; }
                try { input.Text = File.ReadAllText(input.FullPath); input.Document = XamlToFaml.Parse(input.Text); }
                catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { input.Failure = L("XML として読み込めません: ", "not readable as XML: ") + ex.Message; continue; }
                var root = input.Document.Root!;
                input.Class = (string?)root.Attribute(XName.Get("Class", X));
                if (input.Class == null) { input.Failure = L("x:Class がありません (C# のクラスにできません。XAML のまま使用してください)", "no x:Class (there is no class to generate; keep it XAML)"); continue; }
                if (!projectMode) input.ApplicationDefinition = root.Name == XName.Get("Application", P) && !noMain;
                if (root.Name == XName.Get("ResourceDictionary", P))
                    input.Note = L("ResourceDictionary です。Source (URI) では読み込めなくなるため、new で作成してください", "a ResourceDictionary: create it with new, it can no longer be loaded by Source (URI)");
                string relative = input.ProjectPath[..^Path.GetExtension(input.ProjectPath).Length] + ".g.cs";
                input.Output = outputRoot.Length > 0 ? Path.Combine(outputRoot, relative) : Path.Combine(Path.GetDirectoryName(input.FullPath)!, Path.GetFileName(relative));
            }
            var outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in inputs.Where(i => i.Failure == null))
                if (!outputs.Add(input.Output!)) input.Failure = L("出力ファイルが別の XAML と重複しています: ", "its output file is that of another XAML file: ") + input.Output;

            // 2. The StartupUri of an Application is created directly (it must be one of the converted files).
            foreach (var app in inputs.Where(i => i.Failure == null && i.Document!.Root!.Name == XName.Get("Application", P)))
            {
                if (app.Document!.Root!.Attribute("StartupUri") is not { } startupUri) continue;
                string? target = XamlToFaml.ResolveStartup(startupUri.Value, Path.GetDirectoryName(app.ProjectPath) ?? "");
                var startup = target == null ? null : inputs.FirstOrDefault(i => i.Class != null && string.Equals(i.ProjectPath, target, StringComparison.OrdinalIgnoreCase));
                if (startup != null) app.Note = (app.Note == null ? "" : app.Note + "; ") + "StartupUri -> " + startup.Class;
                app.StartupClass = startup?.Class;
            }

            // 3. Convert.
            ReflectionTypeSystem? types = null;
            int failed = 0, converted = 0;
            try
            {
                foreach (var input in inputs)
                {
                    if (input.Failure != null) { Report(input); failed++; continue; }
                    try
                    {
                        types ??= new ReflectionTypeSystem(references.Count > 0 ? references : ReflectionTypeSystem.InstalledWpfReferences());
                        // The XAML as FAML (an intermediate form only), with XAML's defaults: a public class, Main for
                        // the ApplicationDefinition only, the StartupUri class created directly when it was converted too.
                        string faml = XamlToFaml.ToFaml(input.Text, input.Document!, input.ApplicationDefinition ? "ApplicationDefinition" : "Page", input.StartupClass);
                        string folder = Path.GetDirectoryName(input.ProjectPath) ?? "";
                        string? baseUri = assembly == null ? null
                            : "pack://application:,,,/" + assembly + ";component/" + string.Concat(folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(s => s + "/"));
                        string code = new WpfCompiler(types, baseUri) { Standalone = true }.Compile(faml);
                        code = code.Replace("// <auto-generated/>\n", "// <auto-generated/>\n" + Marker + input.ProjectPath.Replace('\\', '/') + "\n");
                        Write(input.Output!, code, force);
                        converted++;
                        Report(input);
                    }
                    catch (Exception ex) when (ex is FamlException or XmlException)
                    {
                        input.Failure = ex.Message;
                        Report(input);
                        failed++;
                    }
                }
            }
            finally { types?.Dispose(); }
            Console.WriteLine(L($"X2CC: {inputs.Count} 個中 {converted} 個の XAML ファイルを C# に変換しました。", $"X2CC: {converted} of {inputs.Count} XAML file(s) converted to C#."));
            return failed == 0 ? 0 : 1;
        }

        static void Report(Input input)
        {
            if (input.Failure != null) Console.WriteLine($"{input.FullPath}: error X2CC001: {input.Failure}");
            else Console.WriteLine($"C#    {input.ProjectPath} -> {input.Output}{(input.Note != null ? "  (" + input.Note + ")" : "")}");
        }

        // Generated files are replaced; any other existing file only with --force.
        static void Write(string path, string code, bool force)
        {
            if (File.Exists(path) && !force)
            {
                string head = string.Concat(File.ReadLines(path).Take(2));
                if (!head.Contains(Marker.Trim(), StringComparison.Ordinal))
                    throw new FamlException(L($"出力ファイル '{path}' は X2CC が生成したものではありません。上書きするには --force を指定してください。", $"The output file '{path}' was not generated by X2CC; use --force to overwrite it."));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path) || File.ReadAllText(path) != code) File.WriteAllText(path, code, new UTF8Encoding(false));
        }

        // An SDK-style C# project: its Page and ApplicationDefinition items, resolved references and assembly name.
        static (List<Input>, List<string>, string) Evaluate(string project, string? configuration, string? framework)
        {
            if (!File.Exists(project)) throw new ConversionException(L("プロジェクトが見つかりません: ", "Project not found: ") + project);
            if (!project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) throw new ConversionException(L("C# の .csproj プロジェクトを指定してください。", "Expected a C# .csproj project."));
            var common = new List<string> { "msbuild", project, "-nologo" };
            if (configuration != null) common.Add("-p:Configuration=" + configuration);
            if (framework == null)
            {
                using var props = JsonDocument.Parse(Exec([.. common, "-getProperty:TargetFramework", "-getProperty:TargetFrameworks"]));
                var p = props.RootElement.GetProperty("Properties");
                framework = p.GetProperty("TargetFramework").GetString() is { Length: > 0 } single ? null
                    : (p.GetProperty("TargetFrameworks").GetString() ?? "").Split(';').Select(t => t.Trim()).FirstOrDefault(t => t.Length > 0);
            }
            if (framework != null) common.Add("-p:TargetFramework=" + framework);
            // References as the build resolves them (restored first).
            using var result = JsonDocument.Parse(Exec([.. common, "-restore", "-t:ResolveReferences", "-getItem:ReferencePath", "-getItem:Page", "-getItem:ApplicationDefinition", "-getProperty:AssemblyName", "-getProperty:MSBuildProjectDirectory"]));
            var root = result.RootElement;
            string directory = root.GetProperty("Properties").GetProperty("MSBuildProjectDirectory").GetString() ?? Path.GetDirectoryName(project)!;
            string assembly = root.GetProperty("Properties").GetProperty("AssemblyName").GetString() ?? Path.GetFileNameWithoutExtension(project);
            var items = root.GetProperty("Items");
            IEnumerable<JsonElement> Items(string name) => items.TryGetProperty(name, out var list) ? list.EnumerateArray() : [];
            string Meta(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
            var references = Items("ReferencePath").Select(e => Meta(e, "FullPath")).Where(p => p.Length > 0).ToList();
            var inputs = new List<Input>();
            foreach (var (kind, item) in Items("ApplicationDefinition").Select(e => ("ApplicationDefinition", e)).Concat(Items("Page").Select(e => ("Page", e))))
            {
                string full = Meta(item, "FullPath");
                if (!full.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)) continue;
                string link = Meta(item, "Link");
                string projectPath = link.Length > 0 ? link : Relative(directory, full);
                if (projectPath.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(projectPath)) projectPath = Path.GetFileName(full);
                inputs.Add(new Input { FullPath = full, ProjectPath = projectPath.Replace('/', '\\'), ApplicationDefinition = kind == "ApplicationDefinition" });
            }
            if (inputs.Count == 0) throw new ConversionException(L("プロジェクトに XAML の Page または ApplicationDefinition がありません。", "The project has no XAML Page or ApplicationDefinition."));
            return (inputs, references, assembly);
        }

        static string Relative(string directory, string path)
        {
            string root = Portable.TrimEndingSeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path[root.Length..] : path;
        }

        static string Exec(List<string> arguments)
        {
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
#if NETFRAMEWORK
            start.Arguments = string.Join(" ", arguments.Select(Portable.QuoteArgument));
#else
            foreach (var a in arguments) start.ArgumentList.Add(a);
#endif
            using var process = Process.Start(start) ?? throw new ConversionException("dotnet");
            var error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new ConversionException(L("MSBuild の評価に失敗しました:\n", "MSBuild evaluation failed:\n") + output + error.Result);
            // -getItem/-getProperty print JSON after any restore output.
            int json = output.IndexOf('{');
            return json < 0 ? throw new ConversionException(output) : output[json..];
        }
    }

    sealed class UsageException(string message) : Exception(message);
    sealed class ConversionException(string message) : Exception(message);
}

sealed class FamlException(string message) : Exception(message);
