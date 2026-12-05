using System.Text;
using System.Xml;
using static FamlText;

// Faml.Compiler [--backend wpf|wpf-fsharp] [--references <file>] [--assembly <name>] (<input.faml> <output> | --batch <file>)
//   --references: a file listing the project's reference assemblies, one path per line (written by the build). The
//                 WPF backend reads their metadata to resolve types, members and literals. Without it, the installed
//                 WPF runtime is used.
//   --assembly:   the assembly the markup is compiled into: relative image, font and dictionary locations resolve
//                 against pack://application:,,,/<assembly>;component/<folder>/, as XAML resolves them.
//   --language:   ja or en, the language of the messages (default: FAML_LANGUAGE, else English for an English UI
//                 language and Japanese otherwise).
//   --batch:      a file with one "input|output[|folder[|codebehind]]" line per file (folder: the markup's folder in the
//                 project, for its base URI; codebehind: wpf-fsharp, the path of the F# code-behind that derives from
//                 the generated base class, or true): all files are compiled by this one process, sharing the reference
//                 metadata (the build passes every out-of-date .faml of a project at once).
//   --codebehind: (one file, wpf-fsharp) the F# code-behind defines the class; only its base class is generated.
//   --codebehinds: (wpf-fsharp) a file listing the project's compiled files: an input X.faml has a code-behind when
//                 its code-behind path (default X.faml.fs) is among them (the build passes it).
// Errors are reported as input(line,column): error FAML001: message (the MSBuild/Visual Studio canonical form).
FamlText.Utf8WhenRedirected();
string backend = "wpf";
string? references = null, batch = null, assembly = null;
bool codeBehindOption = false;
string? codeBehinds = null;
var positional = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--backend" && i + 1 < args.Length) backend = args[++i].ToLowerInvariant();
    else if (args[i] == "--references" && i + 1 < args.Length) references = args[++i];
    else if (args[i] == "--batch" && i + 1 < args.Length) batch = args[++i];
    else if (args[i] == "--assembly" && i + 1 < args.Length) assembly = args[++i];
    else if (args[i] == "--language" && i + 1 < args.Length) FamlText.Set(args[++i]);
    else if (args[i] == "--codebehind") codeBehindOption = true;
    else if (args[i] == "--codebehinds" && i + 1 < args.Length) codeBehinds = args[++i];
    else positional.Add(args[i]);
}
if (batch == null ? positional.Count != 2 : positional.Count != 0)
{
    Console.Error.WriteLine(L("使い方: Faml.Compiler [--backend wpf|wpf-fsharp] [--references <ファイル>] [--language ja|en] (<入力.faml> <出力.g.cs> | --batch <ファイル>)", "usage: Faml.Compiler [--backend wpf|wpf-fsharp] [--references <file>] [--language ja|en] (<input.faml> <output.g.cs> | --batch <file>)"));
    return 2;
}
if (backend is not ("wpf" or "wpf-fsharp")) { Console.Error.WriteLine(L($"error FAML001: バックエンド '{backend}' は定義されていません。", $"error FAML001: Unknown backend '{backend}'.")); return 2; }

List<(string Input, string Output, string Folder, string CodeBehind)> files;
try
{
    files = batch == null
        ? [(positional[0], positional[1], "", codeBehindOption ? "true" : "")]
        : File.ReadAllLines(batch).Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => l.Split('|')).Where(p => p.Length is >= 2 and <= 4)
            .Select(p => (p[0].Trim(), p[1].Trim(), p.Length >= 3 ? p[2].Trim() : "", p.Length == 4 ? p[3].Trim() : "")).ToList();
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"{batch}: error FAML001: {ex.Message}");
    return 1;
}

// Code-behind files (F#): the full paths of the project's compiled files.
HashSet<string> compiled = new(StringComparer.OrdinalIgnoreCase);
if (codeBehinds != null && File.Exists(codeBehinds))
    foreach (string line in File.ReadAllLines(codeBehinds)) if (line.Trim().Length > 0) compiled.Add(Path.GetFullPath(line.Trim()));
ReflectionTypeSystem? types = null;
int failed = 0;
try
{
    foreach (var (input, output, folder, codeBehind) in files)
    {
        try
        {
            var source = File.ReadAllText(input);
            types ??= new ReflectionTypeSystem(references != null
                ? File.ReadAllLines(references).Select(l => l.Trim()).Where(l => l.Length > 0).ToList()
                : ReflectionTypeSystem.InstalledWpfReferences());
            string? baseUri = assembly == null ? null
                : "pack://application:,,,/" + assembly + ";component/" + string.Concat(folder.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => s + "/"));
            // wpf-fsharp: the same compilation, translated to F# (see FsharpCompiler).
            string generated = backend == "wpf" ? new WpfCompiler(types, baseUri).Compile(source) : new FsharpCompiler(types, baseUri).Compile(source, HasCodeBehind(input, codeBehind, compiled));
            var directory = Path.GetDirectoryName(Path.GetFullPath(output));
            Directory.CreateDirectory(directory!);
            if (!File.Exists(output) || File.ReadAllText(output) != generated)
                File.WriteAllText(output, generated, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed file must not leave a stale output behind (the build would otherwise compile the old code), and
            // the other files of the batch are still compiled.
            try { if (File.Exists(output)) File.Delete(output); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Console.Error.WriteLine(Diagnostic(input, ex));
            failed++;
        }
    }
}
finally { types?.Dispose(); }
return failed == 0 ? 0 : 1;

// F#: whether the code-behind defines the class: "true", or the code-behind path (default: input.fs) is compiled.
static bool HasCodeBehind(string input, string codeBehind, HashSet<string> compiled) =>
    codeBehind.Equals("true", StringComparison.OrdinalIgnoreCase)
    || compiled.Contains(Path.GetFullPath(codeBehind.Length > 0 && !codeBehind.Equals("false", StringComparison.OrdinalIgnoreCase) ? codeBehind : input + ".fs"));

// input(line,column): error FAML001: message. FAML errors carry "line N, column M: " (XML errors their line info);
// any other exception is an internal error, reported with its type.
static string Diagnostic(string input, Exception ex)
{
    int line = 0, column = 0;
    string message = ex.Message;
    if (ex is XmlException xml) { line = xml.LineNumber; column = xml.LinePosition; }
    else if (ex is FamlException)
    {
        var m = System.Text.RegularExpressions.Regex.Match(message, @"^line (\d+), column (\d+): (.*)$", System.Text.RegularExpressions.RegexOptions.Singleline);
        if (m.Success) { line = int.Parse(m.Groups[1].Value); column = int.Parse(m.Groups[2].Value); message = m.Groups[3].Value; }
    }
    else if (ex is not (IOException or UnauthorizedAccessException)) message = L($"コンパイラーの内部エラー ({ex.GetType().Name}): {message}", $"Internal compiler error ({ex.GetType().Name}): {message}");
    string location = line > 0 ? $"({line},{Math.Max(1, column)})" : "";
    return $"{input}{location}: error FAML001: {message}";
}

sealed class FamlException(string message) : Exception(message);
