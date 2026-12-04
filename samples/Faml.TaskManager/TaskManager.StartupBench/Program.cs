using System;
using System.IO;
using System.Linq;
using System.Threading;
using TaskManager.Core.Services;

// Usage: TaskManager.StartupBench [--mode jit|r2r|net481] [--runs N] [--warmup N] [--out report.md]
//                                 [--inherit-env] [--faml-env KEY=VALUE ...]
//        TaskManager.StartupBench --core N      (sampling-cycle micro-benchmark of TaskManager.Core)
if (args.Length == 2 && args[0] == "--core") { TaskManager.StartupBench.CoreBenchmark.Run(int.Parse(args[1])); return 0; }
string mode = "jit", output = "";
int runs = 20, warmup = 2;
bool inherit = false;
var famlEnvironment = new System.Collections.Generic.Dictionary<string, string>();
for (int i = 0; i < args.Length; i += 2)
{
    if (args[i] == "--inherit-env") { inherit = true; i--; continue; }
    if (i + 1 >= args.Length) { Console.Error.WriteLine($"Missing value for {args[i]}."); return 2; }
    switch (args[i])
    {
        case "--faml-env": var kv = args[i + 1].Split('=', 2); famlEnvironment[kv[0]] = kv.Length > 1 ? kv[1] : ""; break;
        case "--mode": mode = args[i + 1]; break;
        case "--runs": runs = int.Parse(args[i + 1]); break;
        case "--warmup": warmup = int.Parse(args[i + 1]); break;
        case "--out": output = args[i + 1]; break;
        default: Console.Error.WriteLine($"Unknown option {args[i]}."); return 2;
    }
}
var target = BenchmarkMode.Defaults(System.Reflection.Assembly.GetExecutingAssembly()).FirstOrDefault(m => m.Key == mode);
if (target == null) { Console.Error.WriteLine($"Unknown mode {mode} (jit or r2r)."); return 2; }
if (!target.IsAvailable) { Console.Error.WriteLine($"Build the applications first: {target.FamlPath}, {target.XamlPath}"); return 3; }

Console.WriteLine($"{target.Label}: {runs} runs each, {warmup} warm-up rounds discarded, alternating order.");
var progress = new Progress<BenchmarkProgress>(p => Console.WriteLine($"  [{p.Completed,3}/{p.Total}] {p.Message}"));
var report = await StartupBenchmark.RunAsync(target, runs, warmup, progress, CancellationToken.None, new BenchmarkOptions(inherit, famlEnvironment));
string markdown = report.ToMarkdown();
Console.WriteLine();
Console.WriteLine(markdown);
if (output.Length > 0) File.WriteAllText(output, markdown);
return 0;
