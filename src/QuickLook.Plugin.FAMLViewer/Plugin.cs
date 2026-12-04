using System;
using System.IO;
using System.Windows;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using static FamlText;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>QuickLook viewer for FAML (.faml) files. Requires QuickLook 4.5.0 or later.</summary>
    public sealed class Plugin : IViewer
    {
        /// <summary>The QuickLook version this plugin is built and tested for (QuickLook.Common).</summary>
        public static readonly Version MinimumQuickLook = new Version(4, 5, 0);
        private static readonly bool HostSupported = typeof(ContextObject).Assembly.GetName().Version >= MinimumQuickLook;
        private ViewerPanel _panel;

        // Above the generic text viewer, so .faml files open here.
        public int Priority => 10;

        public void Init() { }

        public bool CanHandle(string path) =>
            HostSupported && !string.IsNullOrEmpty(path) && !Directory.Exists(path) &&
            string.Equals(Path.GetExtension(path), ".faml", StringComparison.OrdinalIgnoreCase);

        public void Prepare(string path, ContextObject context)
        {
            context.Theme = OSThemeHelper.AppsUseDarkTheme() ? Themes.Dark : Themes.Light;
            context.SetPreferredSizeFit(new Size(1160, 800), 0.85);
        }

        public void View(string path, ContextObject context)
        {
            context.IsBusy = true;
            context.Title = Path.GetFileName(path) + " — FAML";
            try
            {
                var document = FamlDocument.Load(path);
                _panel = new ViewerPanel(document, context.Theme == Themes.Dark);
                context.ViewerContent = _panel;
            }
            catch (Exception ex)
            {
                // Unreadable file (locked, deleted, access denied) or an unexpected failure: a message, not a crashed viewer.
                context.ViewerContent = new System.Windows.Controls.TextBlock
                {
                    Text = L("このファイルを表示できませんでした。\n", "This file could not be displayed.\n") + ex.GetType().Name + ": " + ex.Message,
                    Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap,
                };
            }
            finally { context.IsBusy = false; }
        }

        public void Cleanup()
        {
            _panel?.Release();
            _panel = null;
        }
    }
}
