using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

sealed class FamlException(string message) : Exception(message);

internal static class Program
{
    static int Main()
    {
        var options = new CSharpParseOptions(LanguageVersion.CSharp7_3);
        foreach (var name in new[] { "App.xaml", "MainWindow.xaml", "VersionInfoDlg.xaml" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Inputs", name);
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
