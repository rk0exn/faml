using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;
using static FamlText;

namespace Faml.VisualStudio
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideUIContextRule(FamlSelectedContextString,
        name: "FAML file selected or active",
        expression: "Selected | Active",
        termNames: new[] { "Selected", "Active" },
        termValues: new[] { "HierSingleSelectionName:\\.faml$", "ActiveEditorContentType:FAML" })]
    public sealed class FamlPackage : AsyncPackage
    {
        public const string PackageGuidString = "6644ff21-bdbc-4213-8a5b-75e5e323272c";
        public const string FamlSelectedContextString = "caedd975-6351-433e-9f21-5165d7e366e1";
        public static readonly Guid CommandSet = new Guid("9bf9001b-66a9-4c1a-a349-bd415024ff00");
        public const int ConvertToXamlCommandId = 0x0100;
        public const int ShowPreviewCommandId = 0x0101;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            if (await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService commands)
            {
                var command = new OleMenuCommand(ConvertToXamlCompatible, new CommandID(CommandSet, ConvertToXamlCommandId));
                command.BeforeQueryStatus += (s, e) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    var menu = (OleMenuCommand)s;
                    menu.Visible = menu.Enabled = GetTargetFiles().Count > 0;
                    menu.Text = L("XAML 互換の構文に変換", "Convert to XAML-compatible syntax");
                };
                commands.AddCommand(command);

                var preview = new OleMenuCommand((s, e) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    foreach (string path in GetTargetFiles())
                        _ = JoinableTaskFactory.RunAsync(() => FamlPreviewManager.Instance.ShowPreviewAsync(path));
                }, new CommandID(CommandSet, ShowPreviewCommandId));
                preview.BeforeQueryStatus += (s, e) =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    var menu = (OleMenuCommand)s;
                    menu.Visible = menu.Enabled = GetTargetFiles().Count > 0;
                    menu.Text = L("FAML プレビューを表示", "Show FAML Preview");
                };
                commands.AddCommand(preview);
            }
        }

        private void ConvertToXamlCompatible(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = (DTE2)GetService(typeof(DTE));
            int changed = 0;
            var errors = new List<string>();
            foreach (string path in GetTargetFiles())
            {
                try { if (ConvertFile(dte, path)) changed++; }
                catch (FormatException ex) { errors.Add(Path.GetFileName(path) + ": " + ex.Message); }
            }
            if (errors.Count == 0)
            {
                dte.StatusBar.Text = changed == 0
                    ? L("FAML: 選択したファイルは既に XAML 互換の構文です。", "FAML: the selected files already use XAML-compatible syntax.")
                    : L($"FAML: {changed} 個のファイルを XAML 互換の構文に変換しました。", $"FAML: converted {changed} file(s) to XAML-compatible syntax.");
                return;
            }
            VsShellUtilities.ShowMessageBox(this, L("変換できなかったファイルがあります:\n", "Some files were not converted:\n") + string.Join("\n", errors), "FAML",
                OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }

        /// <summary>Converts an open document through its text buffer (undoable) or a closed file on disk.</summary>
        private static bool ConvertFile(DTE2 dte, string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (Document document in dte.Documents)
            {
                if (!string.Equals(document.FullName, path, StringComparison.OrdinalIgnoreCase)) continue;
                if (!(document.Object("TextDocument") is TextDocument text)) break;
                EditPoint start = text.StartPoint.CreateEditPoint();
                string current = start.GetText(text.EndPoint);
                string converted = FamlXamlSyntax.ToXamlCompatible(current);
                if (converted == current) return false;
                start.ReplaceText(text.EndPoint, converted, (int)vsEPReplaceTextOptions.vsEPReplaceTextKeepMarkers);
                return true;
            }
            Encoding encoding;
            string source;
            using (var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
            {
                source = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
            }
            string result = FamlXamlSyntax.ToXamlCompatible(source);
            if (result == source) return false;
            File.WriteAllText(path, result, encoding);
            return true;
        }

        private List<string> GetTargetFiles()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var files = new List<string>();
            if (!(GetService(typeof(DTE)) is DTE2 dte)) return files;
            var selected = dte.SelectedItems;
            if (selected != null)
            {
                foreach (SelectedItem item in selected)
                {
                    var projectItem = item.ProjectItem;
                    if (projectItem == null || projectItem.FileCount < 1) continue;
                    string path = projectItem.FileNames[1];
                    if (IsFaml(path)) files.Add(path);
                }
            }
            if (files.Count == 0 && dte.ActiveDocument != null && IsFaml(dte.ActiveDocument.FullName)) files.Add(dte.ActiveDocument.FullName);
            return files;
        }

        private static bool IsFaml(string path) =>
            !string.IsNullOrEmpty(path) && path.EndsWith(".faml", StringComparison.OrdinalIgnoreCase);
    }
}
