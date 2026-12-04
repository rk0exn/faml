using System.Diagnostics;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

return await Migrator.Run(args);

static class Migrator
{
    private const string Usage = "Usage: x2fmigrate <project.csproj> [--output <new-directory>] [--framework-project <WPFExtension.FAMLFramework.csproj>] [--configuration <name>] [--platform <name>] [--msbuild <path>] [--faml-dotnet <10|11|Auto>]\n"
        +"       x2fmigrate --build <request.txt>   (the build-time XAML upgrade; run by WPFExtension.FAMLFramework.targets)";
    private static readonly StringComparison PathComparison = Portable.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static async Task<int> Run(string[] args)
    {
        string? stage = null;
        try
        {
            if (args.Length == 0 || args.Contains("--help") || args.Contains("-h")) { Console.WriteLine(Usage); return args.Length == 0 ? 2 : 0; }
            if (args[0] == "--build")
            {
                if (args.Length != 2) throw new MigrationException("--build takes one request file.");
                return XamlUpgrade.Run(args[1]);
            }
            string project = Path.GetFullPath(args[0]);
            string? outputOption = null, frameworkOption = null, configuration = null, platform = null, msbuildOption = null, famlDotNet = null;
            for (int i = 1; i < args.Length; i++)
            {
                if (i + 1 >= args.Length) throw new MigrationException("Missing value for " + args[i]);
                switch (args[i++])
                {
                    case "--output": if (outputOption != null) throw new MigrationException("Duplicate --output."); outputOption = args[i]; break;
                    case "--framework-project": if (frameworkOption != null) throw new MigrationException("Duplicate --framework-project."); frameworkOption = args[i]; break;
                    case "--configuration": if (configuration != null) throw new MigrationException("Duplicate --configuration."); configuration = args[i]; break;
                    case "--platform": if (platform != null) throw new MigrationException("Duplicate --platform."); platform = args[i]; break;
                    case "--msbuild": if (msbuildOption != null) throw new MigrationException("Duplicate --msbuild."); msbuildOption = args[i]; break;
                    case "--faml-dotnet": if (famlDotNet != null) throw new MigrationException("Duplicate --faml-dotnet."); famlDotNet = args[i]; break;
                    default: throw new MigrationException("Unknown argument: " + args[i - 1]);
                }
            }
            // The .NET of the FAML compiler (FamlToolDotNetVersion): 10 or 11 (Auto, the default: the SDK's).
            if (famlDotNet != null)
            {
                if (famlDotNet is not ("10" or "11" or "Auto")) throw new MigrationException("--faml-dotnet must be 10, 11 or Auto.");
                if (famlDotNet == "Auto") famlDotNet = null;
            }
            if (!File.Exists(project)) throw new MigrationException("Project not found: " + project);
            string extension = Path.GetExtension(project);
            if (extension.Equals(".fsproj", PathComparison)) throw new MigrationException("Existing F# code-behind cannot safely be migrated automatically. The experimental F# builder requires manual integration. No files were changed.");
            if (!extension.Equals(".csproj", PathComparison)) throw new MigrationException("Expected a C# .csproj project.");
            string source = Path.GetFullPath(Path.GetDirectoryName(project)!);
            string output = Path.GetFullPath(outputOption ?? Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileName(source) + ".faml-migrated"));
            if (Directory.Exists(output) || File.Exists(output)) throw new MigrationException("Output already exists; choose a new directory: " + output);
            if (ContainsPath(source, output) || ContainsPath(output, source)) throw new MigrationException("The output and source directories must not contain one another.");
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            XDocument doc;
            using (var reader = XmlReader.Create(project, settings)) doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
            XElement root = doc.Root ?? throw new MigrationException("Empty project file.");
            bool legacy = root.Attribute("Sdk") == null && !root.Elements().Any(x => x.Name.LocalName == "Sdk");
            if (root.Descendants().Any(e => (e.Name.LocalName is "Page" or "ApplicationDefinition") && (e.Attribute("Condition") != null || e.Parent?.Attribute("Condition") != null)))
                throw new MigrationException("Conditioned Page/ApplicationDefinition items require manual migration; no conditions were changed.");
            CheckInputs(source);
            string framework = LocateFramework(frameworkOption);
            string famlRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(framework)!, "..", ".."));
            string props = Path.Combine(famlRoot, "buildTransitive", "WPFExtension.FAMLFramework.props");
            string targets = Path.Combine(famlRoot, "buildTransitive", "WPFExtension.FAMLFramework.targets");
            if (!File.Exists(framework) || !File.Exists(props) || !File.Exists(targets)) throw new MigrationException("Framework source project or its buildTransitive files were not found; use --framework-project.");
            string engine = legacy ? await LocateMSBuild(msbuildOption) : "dotnet";
            var evalArgs = new List<string>();
            if (!legacy) evalArgs.Add("msbuild");
            evalArgs.Add(project); evalArgs.Add("-nologo");
            evalArgs.Add("-getProperty:TargetFramework,TargetFrameworkVersion,TargetFrameworks,UseWPF,OutputPath,IntermediateOutputPath,BaseOutputPath,BaseIntermediateOutputPath,PreBuildEvent,PostBuildEvent");
            evalArgs.Add("-getItem:Page,ApplicationDefinition,ProjectReference");
            if (configuration != null) evalArgs.Add("-p:Configuration=" + configuration);
            if (platform != null) evalArgs.Add("-p:Platform=" + platform);
            var evaluation = await Exec(engine, evalArgs);
            if (evaluation.ExitCode != 0) throw new MigrationException("MSBuild evaluation failed:\n" + evaluation.Output);
            using var result = JsonDocument.Parse(evaluation.Output);
            var properties = result.RootElement.GetProperty("Properties");
            string T(string key) => properties.GetProperty(key).GetString() ?? "";
            if (!string.IsNullOrEmpty(T("TargetFrameworks"))) throw new MigrationException("Multi-target projects are not supported; targets were not changed.");
            string? frameworkTarget = null;
            if (legacy)
            {
                frameworkTarget = T("TargetFrameworkVersion") switch
                {
                    var version when version.Equals("v4.8", StringComparison.OrdinalIgnoreCase) => "net48",
                    var version when version.Equals("v4.8.1", StringComparison.OrdinalIgnoreCase) => "net481",
                    _ => throw new MigrationException("Legacy projects currently require .NET Framework 4.8 or 4.8.1 WPF; target frameworks are never changed.")
                };
            }
            else if ((!IsSupportedModernTarget(T("TargetFramework"))
                && !T("TargetFramework").Equals("net48", StringComparison.OrdinalIgnoreCase)
                && !T("TargetFramework").Equals("net481", StringComparison.OrdinalIgnoreCase)) || !T("UseWPF").Equals("true", StringComparison.OrdinalIgnoreCase))
                throw new MigrationException("Unsupported target framework or platform. Supported: SDK C# WPF targeting .NET 10 or 11, .NET Framework 4.8 or 4.8.1, and legacy C# WPF targeting .NET Framework 4.8 or 4.8.1. Frameworks are never changed.");
            foreach (string name in new[] { "OutputPath", "IntermediateOutputPath", "BaseOutputPath", "BaseIntermediateOutputPath" })
            {
                string path = T(name);
                if (path.Length != 0 && !ContainsPath(source, Path.GetFullPath(Path.Combine(source, path))))
                    throw new MigrationException(name + " points outside the project directory; isolated build cannot be guaranteed: " + path);
            }
            if (T("PreBuildEvent").Length != 0 || T("PostBuildEvent").Length != 0)
                throw new MigrationException("Projects with pre/post-build commands require manual migration; their effects cannot be isolated.");
            if (root.Descendants().Any(e => e.Name.LocalName == "Target"))
                throw new MigrationException("Projects with custom inline MSBuild targets require manual migration; their effects cannot be isolated.");
            foreach (var reference in result.RootElement.GetProperty("Items").GetProperty("ProjectReference").EnumerateArray())
            {
                string referencePath = Path.GetFullPath(reference.GetProperty("FullPath").GetString()!);
                if (!ContainsPath(source, referencePath)) throw new MigrationException("External project references require manual migration: " + referencePath);
            }
            var paths = new List<(string Kind, string Relative)>();
            foreach (string kind in new[] { "Page", "ApplicationDefinition" })
                foreach (var item in result.RootElement.GetProperty("Items").GetProperty(kind).EnumerateArray())
                {
                    string full = Path.GetFullPath(item.GetProperty("FullPath").GetString()!);
                    if (!ContainsPath(source, full) || !Path.GetExtension(full).Equals(".xaml", PathComparison)) throw new MigrationException("External or unsupported " + kind + " item: " + full);
                    string relative = Portable.RelativePath(source, full);
                    if (!File.Exists(full)) throw new MigrationException("XAML file not found: " + full);
                    paths.Add((kind, relative));
                }
            if (paths.Count == 0) throw new MigrationException("No supported evaluated XAML items were found. SDK packages may need to be restored first.");

            if (paths.Select(p => p.Relative).Distinct(Portable.IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).Count() != paths.Count)
                throw new MigrationException("The same XAML file is included more than once.");
            foreach (var path in paths)
                if (File.Exists(Path.Combine(source, Path.ChangeExtension(path.Relative, ".faml")))) throw new MigrationException("A destination FAML file already exists: " + path.Relative);
            if (legacy)
            {
                var frameworkBuild = await Exec("dotnet", ["build", framework, "--nologo", "-c", "Release", "-f", frameworkTarget!]);
                if (frameworkBuild.ExitCode != 0) throw new MigrationException($"Could not build the {frameworkTarget} FAML runtime:\n" + frameworkBuild.Output);
            }
            string parent = Path.GetDirectoryName(output)!;
            if (!Directory.Exists(parent)) throw new MigrationException("Output parent directory does not exist: " + parent);
            stage = Path.Combine(parent, ".x2fmigrate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            CopyDirectory(source, stage);
            foreach (var path in paths) File.WriteAllText(Path.Combine(stage, Path.ChangeExtension(path.Relative, ".faml")), XamlUpgrade.ToFaml(File.ReadAllText(Path.Combine(source, path.Relative))), new System.Text.UTF8Encoding(false));
            AddIntegration(doc, paths, framework, props, targets, famlRoot, frameworkTarget, famlDotNet);
            doc.Save(Path.Combine(stage, Path.GetFileName(project)), SaveOptions.DisableFormatting);
            Console.WriteLine($"Checking {paths.Count} FAML files in an isolated copy...");
            var buildArgs = new List<string>();
            if (!legacy) buildArgs.Add("build");
            buildArgs.Add(Path.Combine(stage, Path.GetFileName(project)));
            if (legacy) buildArgs.Add("-restore");
            buildArgs.Add("-nologo"); buildArgs.Add("-v:minimal");
            if (configuration != null) buildArgs.Add("-p:Configuration=" + configuration);
            if (platform != null) buildArgs.Add("-p:Platform=" + platform);
            var build = await Exec(engine, buildArgs);
            Console.Write(build.Output);
            if (build.ExitCode != 0) throw new MigrationException("Converted copy failed its build; no output was published. Unsupported syntax or missing project dependencies may require manual work.");
            // Only directories in our newly created staging tree are removed.
            foreach (string dir in new[] { "bin", "obj" }) { string p = Path.Combine(stage, dir); if (Directory.Exists(p)) Directory.Delete(p, true); }
            Directory.Move(stage, output);
            stage = null;
            Console.WriteLine("Migration succeeded. Output: " + output);
            Console.WriteLine("The generated project references the FAML framework source at " + framework);
            return 0;
        }
        catch (Exception ex) when (ex is MigrationException or XmlException or JsonException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine("x2fmigrate: " + ex.Message);
            return 1;
        }
        finally
        {
            if (stage != null && Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }

    private static void AddIntegration(XDocument doc, List<(string Kind, string Relative)> paths, string framework, string props, string targets, string rootDir, string? frameworkTarget, string? famlDotNet)
    {
        var root = doc.Root!; XNamespace ns = root.Name.Namespace;
        bool legacy = frameworkTarget != null;
        string E(string path) => path.Replace("/", "\\");
        // The migrated markup is FAML: no XAML is left for the build-time upgrade.
        var properties = new XElement(ns + "PropertyGroup",
            new XElement(ns + "EnableDefaultFamlItems", "false"),
            new XElement(ns + "FamlUpgradeXaml", "false"));
        if (famlDotNet != null) properties.Add(new XElement(ns + "FamlToolDotNetVersion", famlDotNet));
        // After the props: the tools they selected (_FamlToolTfm/_FamlToolExt: --faml-dotnet, the SDK's .NET, or the .NET Framework build).
        var compiler = new XElement(ns + "PropertyGroup",
            new XElement(ns + "FamlCompilerPath", E(Path.Combine(rootDir, "src", "Faml.Compiler", "bin", legacy ? "Release" : "$(Configuration)", "$(_FamlToolTfm)", "Faml.Compiler$(_FamlToolExt)"))));
        if (legacy) properties.Add(new XElement(ns + "UseWPF", "true"));

        var group = new XElement(ns + "ItemGroup");
        if (legacy) group.Add(new XElement(ns + "Reference", new XAttribute("Include", "WPFExtension.FAMLFramework"),
            new XElement(ns + "HintPath", E(Path.Combine(Path.GetDirectoryName(framework)!, "bin", "Release", frameworkTarget!, "WPFExtension.FAMLFramework.dll")))));
        else group.Add(new XElement(ns + "ProjectReference", new XAttribute("Include", E(framework))));
        foreach (var path in paths)
        {
            group.Add(new XElement(ns + path.Kind, new XAttribute("Remove", E(path.Relative))));
            group.Add(new XElement(ns + "Faml", new XAttribute("Include", E(Path.ChangeExtension(path.Relative, ".faml")))));
        }
        root.Add(properties, new XElement(ns + "Import", new XAttribute("Project", E(props))), compiler, group, new XElement(ns + "Import", new XAttribute("Project", E(targets))));
    }

    /// <summary>netN.0-windows for .NET 10 and 11 (the package's .NET targets; the newest validated).</summary>
    private static bool IsSupportedModernTarget(string targetFramework)
    {
        var match = System.Text.RegularExpressions.Regex.Match(targetFramework, @"^net(?<major>\d+)\.0-windows", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups["major"].Value, out int major) && major is >= 10 and <= 11;
    }

    private static async Task<string> LocateMSBuild(string? option)
    {
        if (option != null)
        {
            string path = Path.GetFullPath(option);
            if (!File.Exists(path)) throw new MigrationException("MSBuild not found: " + path);
            return path;
        }
        if (!Portable.IsWindows) throw new MigrationException("Legacy .NET Framework migration requires Windows and Visual Studio MSBuild.");
        string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere)) throw new MigrationException("Visual Studio MSBuild was not found; pass --msbuild <path>.");
        var result = await Exec(vswhere, ["-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe"]);
        string? exe = result.ExitCode == 0 ? result.Output.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(File.Exists) : null;
        return exe ?? throw new MigrationException("Visual Studio MSBuild was not found; pass --msbuild <path>.");
    }

    private static string LocateFramework(string? option)
    {
        if (option != null) return Path.GetFullPath(option);
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "src", "WPFExtension.FAMLFramework", "WPFExtension.FAMLFramework.csproj");
            if (File.Exists(p)) return p;
        }
        throw new MigrationException("Cannot locate the framework source; supply --framework-project.");
    }

    private static bool ContainsPath(string directory, string path)
    {
        string d = Portable.TrimEndingSeparator(Path.GetFullPath(directory));
        string p = Path.GetFullPath(path);
        return p.Equals(d, PathComparison) || p.StartsWith(d + Path.DirectorySeparatorChar, PathComparison);
    }

    private static void CheckInputs(string source)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new MigrationException("Symbolic links and junctions in project trees are not supported: " + entry);
            string name = Path.GetFileName(entry);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (name is "bin" or "obj" or ".vs" or ".git") continue;
                CheckInputs(entry);
            }
            else if (Path.GetExtension(entry).Equals(".faml", PathComparison))
                throw new MigrationException("Existing .faml files require manual migration: " + entry);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new MigrationException("Symbolic links and junctions in project trees are not supported: " + entry);
            string name = Path.GetFileName(entry);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (name is "bin" or "obj" or ".vs" or ".git") continue;
                string child = Path.Combine(destination, name); Directory.CreateDirectory(child); CopyDirectory(entry, child);
            }
            else File.Copy(entry, Path.Combine(destination, name));
        }
    }

    private static async Task<(int ExitCode, string Output)> Exec(string command, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(command) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
#if NETFRAMEWORK
        psi.Arguments = string.Join(" ", args.Select(Portable.QuoteArgument));
#else
        foreach (string arg in args) psi.ArgumentList.Add(arg);
#endif
        using var p = Process.Start(psi) ?? throw new MigrationException("Could not start " + command);
        Task<string> stdout = p.StandardOutput.ReadToEndAsync(), stderr = p.StandardError.ReadToEndAsync();
#if NETFRAMEWORK
        await Task.Run(p.WaitForExit);
#else
        await p.WaitForExitAsync();
#endif
        return (p.ExitCode, (await stdout) + (await stderr));
    }
}
sealed class MigrationException(string message) : Exception(message);


