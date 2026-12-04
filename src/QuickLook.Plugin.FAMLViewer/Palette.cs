using System.Windows;
using System.Windows.Media;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>Colors of the viewer (light and dark, following the Windows app mode as QuickLook does).</summary>
    internal sealed class Palette
    {
        public static Palette For(bool dark) => dark ? Dark : Light;

        public static readonly Palette Light = new Palette(false,
            text: "#1A1A1A", muted: "#666666", accent: "#0078D4", badge: "#E8E8E8", notice: "#FFF4CE", canvas: "#F0F0F0", border: "#E1E1E1", hover: "#0F000000",
            code: "#FFFFFF", element: "#800000", attribute: "#C50000", value: "#0000FF", punctuation: "#0000FF", comment: "#008000",
            faml: "#AF00DB", extension: "#795E26", directive: "#267F99", entity: "#A31515");

        public static readonly Palette Dark = new Palette(true,
            text: "#F0F0F0", muted: "#A8A8A8", accent: "#4CC2FF", badge: "#3A3A3A", notice: "#433519", canvas: "#2B2B2B", border: "#3A3A3A", hover: "#14FFFFFF",
            code: "#1E1E1E", element: "#569CD6", attribute: "#9CDCFE", value: "#CE9178", punctuation: "#808080", comment: "#6A9955",
            faml: "#C586C0", extension: "#DCDCAA", directive: "#4EC9B0", entity: "#D7BA7D");

        private Palette(bool dark, string text, string muted, string accent, string badge, string notice, string canvas, string border, string hover,
            string code, string element, string attribute, string value, string punctuation, string comment, string faml, string extension, string directive, string entity)
        {
            IsDark = dark;
            Text = Brush(text); Muted = Brush(muted); Accent = Brush(accent); Badge = Brush(badge); Notice = Brush(notice);
            Canvas = Brush(canvas); Border = Brush(border); Hover = Brush(hover); Code = Brush(code);
            Element = Brush(element); Attribute = Brush(attribute); Value = Brush(value); Punctuation = Brush(punctuation);
            Comment = Brush(comment); Faml = Brush(faml); Extension = Brush(extension); Directive = Brush(directive); Entity = Brush(entity);
        }

        public bool IsDark { get; }
        public Brush Text { get; }
        public Brush Muted { get; }
        public Brush Accent { get; }
        public Brush Badge { get; }
        public Brush Notice { get; }
        public Brush Canvas { get; }
        public Brush Border { get; }
        public Brush Hover { get; }
        public Brush Code { get; }
        public Brush Element { get; }
        public Brush Attribute { get; }
        public Brush Value { get; }
        public Brush Punctuation { get; }
        public Brush Comment { get; }
        public Brush Faml { get; }
        public Brush Extension { get; }
        public Brush Directive { get; }
        public Brush Entity { get; }

        /// <summary>Publishes the viewer colors as the resources ViewerPanel.faml uses (DynamicResource).</summary>
        public void Apply(ResourceDictionary resources)
        {
            resources["Viewer.Foreground"] = Text;
            resources["Viewer.Muted"] = Muted;
            resources["Viewer.Accent"] = Accent;
            resources["Viewer.Badge"] = Badge;
            resources["Viewer.Notice"] = Notice;
            resources["Viewer.Canvas"] = Canvas;
            resources["Viewer.Border"] = Border;
            resources["Viewer.Hover"] = Hover;
            resources["Viewer.Code"] = Code;
        }

        private static Brush Brush(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
    }
}
