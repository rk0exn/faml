using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

sealed class FamlException(string message) : Exception(message);

internal static class Program
{
    static int Main()
    {
        // .NET Framework projects compile with C# 7.3 by default: the generated C# must not need a newer language version.
        var options = new CSharpParseOptions(LanguageVersion.CSharp7_3);
        var inputs = Path.Combine(AppContext.BaseDirectory, "Inputs");
        var paths = Directory.GetFiles(inputs, "*.faml", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) { Console.Error.WriteLine("No inputs in " + inputs); return 1; }
        foreach (var path in paths)
        {
            var name = Path.GetRelativePath(inputs, path);
            var generated = new WpfCompiler(FamlTestTypes.Wpf).Compile(File.ReadAllText(path));
            var errors = CSharpSyntaxTree.ParseText(generated, options, name + ".g.cs")
                .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0)
            {
                foreach (var error in errors) Console.Error.WriteLine(error);
                return 1;
            }
            Console.WriteLine(name + ": generated C# 7.3 syntax passed.");
        }
        return 0;
    }
}

// WPF metadata of the installed runtime, read once (the compiler resolves types and literals from it).
static class FamlTestTypes
{
    public static readonly ReflectionTypeSystem Wpf = new(ReflectionTypeSystem.InstalledWpfReferences());
}
