using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using static FamlText;

sealed class FamlException(string message) : Exception(message);

[Generator(LanguageNames.CSharp)]
public sealed class FamlSourceGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor CompileError = new(
        "FAML001", "FAML compilation failed", "{0}", "FAML", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // The compilation supplies the type information (references and the project's own types).
        var inputs = context.AdditionalTextsProvider.Combine(context.AnalyzerConfigOptionsProvider).Combine(context.CompilationProvider);
        context.RegisterSourceOutput(inputs, static (output, input) => Generate(output, input.Left.Left, input.Left.Right, input.Right));
    }

    // The markup's base URI, as XAML gives a BAML resource: pack://application:,,,/Assembly;component/Folder/ (the
    // folder relative to the project directory). Null when the file is outside the project directory.
    private static string? BaseUri(string path, AnalyzerConfigOptionsProvider options, Compilation compilation)
    {
        if (compilation.AssemblyName is not { Length: > 0 } assembly) return null;
        if (!options.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? projectDir) || string.IsNullOrWhiteSpace(projectDir)) return null;
        string full = System.IO.Path.GetFullPath(path), root = System.IO.Path.GetFullPath(projectDir);
        if (!root.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)) root += System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        string folder = System.IO.Path.GetDirectoryName(full.Substring(root.Length)) ?? "";
        return "pack://application:,,,/" + assembly + ";component/" + string.Concat(folder.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(f => f + "/"));
    }

    private static void Generate(SourceProductionContext context, AdditionalText file, AnalyzerConfigOptionsProvider options, Compilation compilation)
    {
        if (!options.GetOptions(file).TryGetValue("build_metadata.AdditionalFiles.FamlInput", out string? included) ||
            !string.Equals(included, "true", StringComparison.OrdinalIgnoreCase)) return;
        // The build's message language (FamlLanguage: ja or en; Japanese when not given).
        options.GlobalOptions.TryGetValue("build_property.FamlLanguage", out string? language);
        using var languageScope = FamlText.Use(language ?? "ja");
        string backend = options.GlobalOptions.TryGetValue("build_property.FamlBackend", out string? configured) && !string.IsNullOrWhiteSpace(configured)
            ? configured.Trim().ToLowerInvariant() : "wpf";
        var source = file.GetText(context.CancellationToken);
        if (source == null)
        {
            context.ReportDiagnostic(Diagnostic.Create(CompileError, Location.None, L($"FAML の入力 '{file.Path}' を読み込めません。", $"Cannot read FAML input '{file.Path}'.")));
            return;
        }
        try
        {
            string input = source.ToString();
            string result = backend switch {
                "wpf" => new WpfCompiler(new RoslynTypeSystem(compilation), BaseUri(file.Path, options, compilation)).Compile(input),
                _ => throw new FamlException(L($"バックエンド '{backend}' は C# のソース生成に対応していません。", $"Backend '{backend}' does not support C# source generation."))
            };
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Path)));
            context.AddSource("Faml_" + hash + ".g.cs", SourceText.From(result, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is FamlException or XmlException or ArgumentException or InvalidOperationException)
        {
            int line = 0, column = 0;
            string message = ex.Message;
            if (ex is XmlException xml) { line = xml.LineNumber; column = xml.LinePosition; }
            else
            {
                // "line N, column M: message": the position becomes the diagnostic's location (as in the compiler's output).
                var match = Regex.Match(message, @"^line\s+(\d+),\s+column\s+(\d+):\s*(.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
                if (match.Success) { int.TryParse(match.Groups[1].Value, out line); int.TryParse(match.Groups[2].Value, out column); message = match.Groups[3].Value; }
            }
            Location location = Location.None;
            if (line > 0 && line <= source.Lines.Count)
            {
                var sourceLine = source.Lines[line - 1];
                int offset = Math.Min(sourceLine.End, sourceLine.Start + Math.Max(0, column - 1));
                var span = new TextSpan(offset, 0);
                location = Location.Create(file.Path, span, source.Lines.GetLinePositionSpan(span));
            }
            else location = Location.Create(file.Path, new TextSpan(0, 0), new LinePositionSpan(new LinePosition(0, 0), new LinePosition(0, 0)));
            context.ReportDiagnostic(Diagnostic.Create(CompileError, location, message));
        }
    }
}
