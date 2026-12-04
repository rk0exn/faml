using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using static FamlText;

namespace Faml.VisualStudio
{
    [Export(typeof(IWpfTextViewCreationListener))]
    [ContentType(FamlContentTypes.Faml)]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class FamlPreviewViewListener : IWpfTextViewCreationListener
    {
        [Import] internal ITextDocumentFactoryService Documents = null;

        public void TextViewCreated(IWpfTextView textView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!Documents.TryGetTextDocument(textView.TextDataModel.DocumentBuffer, out var document)) return;
            FamlPreviewManager.Instance.Attach(textView, document);
        }
    }

    /// <summary>
    /// Shows a .faml document in the Visual Studio XAML designer without changing its FAML syntax: the FAML is
    /// converted to XAML (<see cref="FamlXamlSyntax"/>) into a preview file,
    /// <c>obj\faml\preview\&lt;path&gt;.xaml</c>, which the FAML build targets add to the project as a
    /// <c>FamlPreview</c> item (never compiled). That file is opened in the XAML designer and kept in sync with the
    /// FAML editor. Edits belong in the .faml file; the preview is regenerated from it.
    /// </summary>
    internal sealed class FamlPreviewManager
    {
        public static readonly Guid XamlDesignerEditorFactory = new Guid("f11acc28-31d1-4c80-a34b-f4e09d3d753c");
        private const string MiscFilesProjectKind = "{66A2671D-8FB5-11D2-AA7E-00C04F688DDE}";

        private static bool IsSdkProject(string projectFile)
        {
            try { return System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(projectFile), @"<Project[^>]*\sSdk\s*="); }
            catch (IOException) { return true; }
        }

        private static bool IsInProject(DTE2 dte, string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var item = dte.Solution.FindProjectItem(path);
            return item?.ContainingProject != null && !string.Equals(item.ContainingProject.Kind, MiscFilesProjectKind, StringComparison.OrdinalIgnoreCase);
        }
        public static FamlPreviewManager Instance { get; } = new FamlPreviewManager();

        private readonly Dictionary<string, Session> _sessions = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Preview file for a .faml file of a project.</summary>
        public static string PreviewPath(string projectFile, string famlPath)
        {
            string projectDir = Path.GetDirectoryName(projectFile);
            string relative = famlPath.StartsWith(projectDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? famlPath.Substring(projectDir.Length + 1)
                : Path.GetFileName(famlPath);
            return Path.Combine(projectDir, "obj", "faml", "preview", Path.ChangeExtension(relative, ".xaml"));
        }

        public void Attach(IWpfTextView view, ITextDocument document)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_sessions.TryGetValue(document.FilePath, out var session))
            {
                session = new Session(this, document);
                _sessions[document.FilePath] = session;
                _ = ThreadHelper.JoinableTaskFactory.RunAsync(() => session.OpenPreviewAsync(activateEditorAfterwards: view));
            }
            session.Views++;
            view.Closed += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (--session.Views > 0) return;
                session.Dispose();
                _sessions.Remove(document.FilePath);
            };
        }

        /// <summary>Opens (or activates) the preview for an open .faml document; used by the "Show FAML preview" command.</summary>
        public async Task ShowPreviewAsync(string famlPath)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (_sessions.TryGetValue(famlPath, out var session)) await session.OpenPreviewAsync(null);
        }

        /// <summary>The preview's XAML text buffer for a .faml buffer (null until the preview is open); used by IntelliSense.</summary>
        public ITextBuffer GetPreviewBuffer(ITextBuffer famlBuffer, out FamlXamlConversion conversion)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            conversion = null;
            foreach (var s in _sessions.Values)
                if (s.Document.TextBuffer == famlBuffer && s.PreviewBuffer != null)
                {
                    conversion = s.SyncNow();
                    return s.PreviewBuffer;
                }
            return null;
        }


        /// <summary>Failure diagnostics: %TEMP%\Faml.VisualStudio.log and the activity log.</summary>
        internal static void Log(string message)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "Faml.VisualStudio.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine); }
            catch (IOException) { }
            ActivityLog.TryLogInformation("FAML", message);
        }

        private sealed class Session : IDisposable
        {
            private readonly FamlPreviewManager _owner;
            private readonly DispatcherTimer _timer;
            private readonly DispatcherTimer _designerTimer;
            private bool _writingPreview;
            private string _previewPath;
            private IVsWindowFrame _frame;
            private IVsTextBuffer _vsPreviewBuffer;
            private string _lastXaml;
            private bool _opening;

            public Session(FamlPreviewManager owner, ITextDocument document)
            {
                _owner = owner;
                Document = document;
                _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (s, e) => { ThreadHelper.ThrowIfNotOnUIThread(); _timer.Stop(); try { SyncNow(); } catch (Exception ex) { Log(L("同期に失敗しました: ", "sync failed: ") + ex); } }, Dispatcher.CurrentDispatcher);
                _timer.Stop();
                _designerTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (s, e) => { ThreadHelper.ThrowIfNotOnUIThread(); _designerTimer.Stop(); try { ApplyDesignerChanges(); } catch (Exception ex) { Log(L("デザイナーの変更の反映に失敗しました: ", "designer change failed: ") + ex); } }, Dispatcher.CurrentDispatcher);
                _designerTimer.Stop();
                document.TextBuffer.Changed += OnChanged;
            }


            public ITextDocument Document { get; }
            public int Views { get; set; }
            private ITextBuffer _previewBuffer;
            public ITextBuffer PreviewBuffer
            {
                get => _previewBuffer;
                private set
                {
                    if (_previewBuffer == value) return;
                    if (_previewBuffer != null) _previewBuffer.Changed -= OnPreviewChanged;
                    _previewBuffer = value;
                    if (_previewBuffer != null) _previewBuffer.Changed += OnPreviewChanged;
                }
            }

            /// <summary>A change of the preview XAML not made by this session comes from the XAML designer.</summary>
            private void OnPreviewChanged(object sender, TextContentChangedEventArgs e)
            {
                if (_writingPreview) return;
                _designerTimer.Stop(); _designerTimer.Start();
            }

            /// <summary>Applies the designer's changes of the generated XAML to the FAML, through the position map.</summary>
            private void ApplyDesignerChanges()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (PreviewBuffer == null) return;
                string newXaml = PreviewBuffer.CurrentSnapshot.GetText();
                var conversion = FamlDocumentState.For(Document.TextBuffer).Get(Document.TextBuffer.CurrentSnapshot, out _);
                // Only when the preview was in sync with the FAML; otherwise the FAML (the source) wins on the next sync.
                if (conversion == null || !SameXaml(conversion.Xaml, _lastXaml)) { _timer.Stop(); _timer.Start(); return; }
                var mapping = conversion.MapXamlChanges(newXaml);
                if (mapping.Rejection != null)
                {
                    // Not an edit the FAML can take over safely (for example a reformat): regenerate the preview from the FAML.
                    Log(L($"デザイナーの変更を {Path.GetFileName(Document.FilePath)} に反映しませんでした: {mapping.Rejection}", $"designer change not applied to {Path.GetFileName(Document.FilePath)}: {mapping.Rejection}"));
                    _lastXaml = null;
                    SyncNow();
                    return;
                }
                _lastXaml = newXaml;
                if (mapping.Changes.Count != 0 && Document.TextBuffer.CurrentSnapshot.GetText() == conversion.Faml)
                {
                    using (var edit = Document.TextBuffer.CreateEdit())
                    {
                        foreach (var c in mapping.Changes) edit.Replace(new Span(c.Start, c.Length), c.Text);
                        edit.Apply();
                    }
                }
                SavePreviewSilently();
            }

            private void OnChanged(object sender, TextContentChangedEventArgs e) { _timer.Stop(); _timer.Start(); }

            /// <summary>The designer normalizes line breaks; that alone is not a difference between FAML and preview.</summary>
            private static bool SameXaml(string a, string b) => a != null && b != null && FamlXamlConversion.NormalizeLineBreaks(a) == FamlXamlConversion.NormalizeLineBreaks(b);

            public async Task OpenPreviewAsync(IWpfTextView activateEditorAfterwards)
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (_opening) return;
                if (_frame != null && ErrorHandler.Succeeded(_frame.IsOnScreen(out int onScreen)) && onScreen != 0) { _frame.Show(); return; }
                _opening = true;
                try
                {
                    var dte = (DTE2)Package.GetGlobalService(typeof(DTE));
                    var item = dte?.Solution.FindProjectItem(Document.FilePath);
                    var project = item?.ContainingProject;
                    if (project == null || string.Equals(project.Kind, MiscFilesProjectKind, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(project.FullName)) return;
                    _previewPath = PreviewPath(project.FullName, Document.FilePath);
                    WriteFile(Convert(Document.TextBuffer.CurrentSnapshot) ?? Placeholder());

                    // The FamlPreview item appears once the project system re-evaluates the new file.
                    // The classic project system (non-SDK .NET Framework projects) does not re-evaluate wildcards, so there the item is added explicitly.
                    bool classic = !IsSdkProject(project.FullName);
                    for (int i = 0; i < (classic ? 1 : 60); i++)
                    {
                        if (IsInProject(dte, _previewPath)) break;
                        await Task.Delay(500);
                        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    }
                    if (classic && !IsInProject(dte, _previewPath))
                    {
                        var added = project.ProjectItems.AddFromFile(_previewPath);
                        try { added.Properties.Item("ItemType").Value = "FamlPreview"; }
                        catch (Exception ex) { Log(L("FamlPreview 項目の種類を設定できませんでした: ", "could not set the FamlPreview item type: ") + ex.Message); }
                        project.Save();
                    }

                    // Open like any .xaml: the XML editor chooser selects the XAML designer and the document gets the
                    // XAML language service (with project context) from the start.
                    // A preview tab restored with the solution opens as a plain editor; reopen it in the designer.
                    var restored = FindFrame(_previewPath);
                    if (restored != null) restored.CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_NoSave);
                    VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, _previewPath, VSConstants.LOGVIEWID.Designer_guid, out _, out _, out _frame);
                    if (_frame == null) return;
                    _frame.SetProperty((int)__VSFPROPID5.VSFPROPID_OverrideCaption, Path.GetFileName(Document.FilePath) + L(" [FAML プレビュー]", " [FAML preview]"));
                    _frame.Show();
                    try { dte.ExecuteCommand("Window.NewVerticalTabGroup"); } catch (Exception) { /* already split or not available */ }
                    PreviewBuffer = FindPreviewBuffer();
                    UseXamlLanguageService();
                    SyncNow();
                    for (int i = 0; i < 40 && FamlPreviewXamlViewTracker.ViewOf(PreviewBuffer) == null; i++)
                    {
                        await Task.Delay(250);
                        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    }
                    // The designer builds its split view after the XAML pane, which can take a while on first use.
                    var frame = _frame;
                    _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
                    {
                        for (int i = 0; i < 120; i++)
                        {
                            await Task.Delay(500);
                            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                            if (_frame != frame || PreviewBuffer == null || CollapseXamlPane(last: i == 119)) return;
                        }
                    });


                    if (activateEditorAfterwards != null)
                    {
                        var famlFrame = FindFrame(Document.FilePath);
                        famlFrame?.Show();
                    }
                }
                catch (Exception ex)
                {
                    Log(L("プレビューに失敗しました: ", "preview failed for ") + Document.FilePath + ": " + ex);
                }
                finally { _opening = false; }
            }

            /// <summary>Converts the current FAML and pushes it to the preview; returns the conversion (or null when malformed).</summary>
            public FamlXamlConversion SyncNow()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var conversion = FamlDocumentState.For(Document.TextBuffer).Get(Document.TextBuffer.CurrentSnapshot, out _);
                var snapshot = Document.TextBuffer.CurrentSnapshot;
                if (conversion == null || _previewPath == null || SameXaml(conversion.Xaml, _lastXaml)) return conversion;
                if (PreviewBuffer == null) PreviewBuffer = FindPreviewBuffer();
                if (PreviewBuffer != null)
                {
                    _writingPreview = true;
                    try
                    {
                        using (var edit = PreviewBuffer.CreateEdit())
                        {
                            edit.Replace(new Span(0, PreviewBuffer.CurrentSnapshot.Length), conversion.Xaml);
                            edit.Apply();
                        }
                        SavePreviewSilently();
                    }
                    finally { _writingPreview = false; }
                }
                else WriteFile(conversion.Xaml);
                _lastXaml = conversion.Xaml;
                return conversion;
            }

            private static string Convert(ITextSnapshot snapshot)
            {
                try { return FamlXamlSyntax.Convert(snapshot.GetText()).Xaml; }
                catch (FamlSyntaxException) { return null; }
            }

            private string Placeholder() =>
                "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><TextBlock Text=\"" +
                System.Security.SecurityElement.Escape(Path.GetFileName(Document.FilePath)) + L(": FAML の構文エラーを修正するとプレビューを表示します。", ": fix the FAML syntax errors to show the preview.") + "\" /></Grid>";

            private void WriteFile(string xaml)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_previewPath));
                if (!File.Exists(_previewPath) || File.ReadAllText(_previewPath) != xaml) File.WriteAllText(_previewPath, xaml, new UTF8Encoding(true));
                _lastXaml = xaml;
            }

            private ITextBuffer FindPreviewBuffer()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var rdt = (IVsRunningDocumentTable)Package.GetGlobalService(typeof(SVsRunningDocumentTable));
                if (rdt == null || ErrorHandler.Failed(rdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, _previewPath, out _, out _, out IntPtr data, out _)) || data == IntPtr.Zero) return null;
                try
                {
                    var docData = System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(data);
                    var textBuffer = docData as IVsTextBuffer;
                    if (textBuffer == null && docData is IVsTextBufferProvider provider && provider.GetTextBuffer(out IVsTextLines lines) == VSConstants.S_OK) textBuffer = lines;
                    if (textBuffer == null) return null;
                    _vsPreviewBuffer = textBuffer;
                    var adapters = ((IComponentModel)Package.GetGlobalService(typeof(SComponentModel))).GetService<IVsEditorAdaptersFactoryService>();
                    return adapters.GetDocumentBuffer(textBuffer);
                }
                finally { System.Runtime.InteropServices.Marshal.Release(data); }
            }

            /// <summary>
            /// Opening the designer through its editor factory leaves the document with the XML language service.
            /// The preview must use the XAML language service so that its IntelliSense (forwarded to the FAML editor)
            /// and diagnostics are XAML-aware.
            /// </summary>
            private void UseXamlLanguageService()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_vsPreviewBuffer == null) return;
                string before = PreviewBuffer?.ContentType.TypeName;
                if (!string.Equals(before, "XAML", StringComparison.OrdinalIgnoreCase))
                {
                    var xamlLanguageService = XamlLanguageService;
                    _vsPreviewBuffer.SetLanguageServiceID(ref xamlLanguageService);
                }
            }

            private static readonly Guid XamlLanguageService = new Guid("cd53c9a1-6bc2-412b-be36-cc715ed8dd41");

            /// <summary>
            /// Shows only the design surface: the code part of a FAML preview is the FAML editor next to it, so the
            /// designer's XAML pane (the generated XAML) is collapsed with the designer's own "collapse pane" button.
            /// The split view is Windows Forms hosted in Visual Studio; it is found from the XAML pane's window. Layout
            /// tracking is turned off for this preview so that ordinary XAML documents keep the user's layout.
            /// When the designer's structure is not as expected, the split view is left unchanged.
            /// </summary>
            private bool CollapseXamlPane(bool last)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                try
                {
                    var view = FamlPreviewXamlViewTracker.ViewOf(PreviewBuffer) as IWpfTextView;
                    var source = view == null ? null : System.Windows.PresentationSource.FromVisual(view.VisualElement) as System.Windows.Interop.HwndSource;
                    System.Windows.Forms.Control container = null;
                    for (IntPtr h = source == null ? IntPtr.Zero : GetParent(source.Handle); h != IntPtr.Zero && container == null; h = GetParent(h))
                    {
                        var control = System.Windows.Forms.Control.FromHandle(h);
                        if (control != null && control.GetType().Name == "SplitViewContainer") container = control;
                    }
                    if (container == null)
                    {
                        if (last) Log(L("プレビュー: デザイナーの分割ビューが見つかりません (XAML ペインは既に折りたたまれている可能性があります)", "preview: designer split view not found (the XAML pane may already be collapsed)"));
                        return false;
                    }
                    var type = container.GetType();
                    type.GetProperty("TrackLayout")?.SetValue(container, false);
                    var items = Descendants(container).OfType<System.Windows.Forms.ToolStrip>().SelectMany(s => s.Items.Cast<System.Windows.Forms.ToolStripItem>()).ToList();
                    var design = items.FirstOrDefault(i => i.Name == "designerButton") as System.Windows.Forms.ToolStripButton;
                    var collapse = items.FirstOrDefault(i => i.Name == "chevronButton");
                    var splitterVisible = type.GetProperty("IsSplitterVisible");
                    if (design == null || collapse == null || splitterVisible == null) { Log(L("プレビュー: デザイナー ペインのボタンが見つからないため、XAML ペインを表示したままにします", "preview: designer pane buttons not found; XAML pane left visible")); return true; }
                    if (!design.Checked) design.PerformClick();
                    if ((bool)splitterVisible.GetValue(container)) collapse.PerformClick();
                    if ((bool)splitterVisible.GetValue(container)) Log(L("プレビュー: XAML ペインが折りたたまれませんでした", "preview: the XAML pane did not collapse"));
                    return true;
                }
                catch (Exception ex) { Log(L("プレビュー: XAML ペインを折りたためませんでした: ", "preview: collapsing the XAML pane failed: ") + ex.Message); return true; }
            }

            private static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control root)
            {
                foreach (System.Windows.Forms.Control child in root.Controls)
                {
                    yield return child;
                    foreach (var d in Descendants(child)) yield return d;
                }
            }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern IntPtr GetParent(IntPtr hWnd);
            private void SavePreviewSilently()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var rdt = (IVsRunningDocumentTable)Package.GetGlobalService(typeof(SVsRunningDocumentTable));
                if (ErrorHandler.Succeeded(rdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, _previewPath, out var hierarchy, out uint itemId, out IntPtr data, out uint cookie)) && data != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.Release(data);
                    rdt.SaveDocuments((uint)__VSRDTSAVEOPTIONS.RDTSAVEOPT_SaveIfDirty, hierarchy, itemId, cookie);
                }
            }

            private static IVsWindowFrame FindFrame(string path)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return VsShellUtilities.IsDocumentOpen(ServiceProvider.GlobalProvider, path, Guid.Empty, out _, out _, out var frame) ? frame : null;
            }

            public void Dispose()
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                _timer.Stop();
                Document.TextBuffer.Changed -= OnChanged;
                try { _frame?.CloseFrame((uint)__FRAMECLOSE.FRAMECLOSE_NoSave); } catch (Exception) { }
                _frame = null;
                _designerTimer.Stop();
                PreviewBuffer = null;
                _vsPreviewBuffer = null;
            }
        }
    }
}
