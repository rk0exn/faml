using System;
using System.Collections.Generic;
using System.IO;
using EnvDTE;
using Microsoft.VisualStudio.TemplateWizard;
using static FamlText;

namespace Faml.VisualStudio
{
    /// <summary>
    /// Publishes the FAML NuGet packages shipped in this extension to a stable per-user package source,
    /// <c>%LOCALAPPDATA%\Faml\packages</c>, which generated projects use through
    /// <c>RestoreAdditionalProjectSources</c>. The folder does not change when the extension is updated, unlike
    /// the extension's install folder, and works for Visual Studio and command-line restores alike.
    /// Also supplies <c>$famlversion$</c> (the package version, e.g. 1.5.0-beta.3), <c>$famltargetframework$</c>
    /// (net10.0-windows or net11.0-windows) and <c>$famltoolsetting$</c>: the wizard asks which .NET to use
    /// (<see cref="FamlDotNetDialog"/>; the newest installed SDK is preselected) and writes it as the project's target
    /// framework and as <c>FamlToolDotNetVersion</c> (the .NET of the FAML tools).
    /// </summary>
    public sealed class FamlTemplateWizard : IWizard
    {
        public const string PackageVersion = FamlBuildInfo.PackageVersion;

        public static string PackageSource =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Faml", "packages");

        public void RunStarted(object automationObject, Dictionary<string, string> replacementsDictionary, WizardRunKind runKind, object[] customParams)
        {
            PublishPackages();
            replacementsDictionary["$famlversion$"] = PackageVersion;
            // The user chooses the .NET (run kinds without UI take the newest installed SDK).
            int major = DefaultDotNet();
            if (runKind == WizardRunKind.AsNewProject && Environment.UserInteractive)
            {
                var dialog = new FamlDotNetDialog(major, HasSdk(10), HasSdk(11));
                if (dialog.ShowModal() != true) throw new WizardCancelledException(L("プロジェクトの作成を取り消しました。", "Project creation was cancelled."));
                major = dialog.SelectedDotNet;
            }
            replacementsDictionary["$famltargetframework$"] = $"net{major}.0-windows";
            replacementsDictionary["$famltoolsetting$"] = Environment.NewLine
                + L("    <!-- FAML ツール (コンパイラ、ソース ジェネレーター、XAML アップグレード) の .NET: 10、11、または SDK に合わせる Auto。 -->",
                    "    <!-- The .NET of the FAML tools: compiler, source generator, XAML upgrade (10, 11, or Auto for the SDK's). -->") + Environment.NewLine
                + $"    <FamlToolDotNetVersion>{major}</FamlToolDotNetVersion>";
        }

        internal static void PublishPackages()
        {
            string shipped = Path.Combine(Path.GetDirectoryName(typeof(FamlTemplateWizard).Assembly.Location), "Packages");
            if (!Directory.Exists(shipped)) throw new WizardBackoutException(L("FAML 拡張機能の Packages フォルダーがありません: ", "The FAML extension is missing its Packages folder: ") + shipped);
            Directory.CreateDirectory(PackageSource);
            foreach (string package in Directory.GetFiles(shipped, "*.nupkg"))
            {
                string target = Path.Combine(PackageSource, Path.GetFileName(package));
                var source = new FileInfo(package);
                var existing = new FileInfo(target);
                if (!existing.Exists || existing.Length != source.Length || existing.LastWriteTimeUtc < source.LastWriteTimeUtc)
                    source.CopyTo(target, overwrite: true);
            }
        }

        /// <summary>The default .NET: the newest (11 or 10) whose SDK is installed.</summary>
        private static int DefaultDotNet() => HasSdk(11) || !HasSdk(10) ? 11 : 10;

        internal static bool HasSdk(int major)
        {
            foreach (string root in new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") })
            {
                string sdk = string.IsNullOrEmpty(root) ? null : Path.Combine(root, "sdk");
                if (sdk != null && Directory.Exists(sdk) && Directory.GetDirectories(sdk, major + ".*").Length != 0) return true;
            }
            return false;
        }

        public bool ShouldAddProjectItem(string filePath) => true;
        public void ProjectFinishedGenerating(Project project) { }
        public void ProjectItemFinishedGenerating(ProjectItem projectItem) { }
        public void BeforeOpeningFile(ProjectItem projectItem) { }
        public void RunFinished() { }
    }
}
