using System.Windows.Controls;
using static FamlText;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>The viewer (ViewerPanel.faml): preview, FAML and XAML sources, and document information.</summary>
    public partial class ViewerPanel : UserControl
    {
        public ViewerPanel(FamlDocument document, bool dark)
        {
            InitializeComponent();
            var palette = Palette.For(dark);
            palette.Apply(Resources);
            var preview = PreviewBuilder.Build(document, palette);
            DataContext = new ViewerModel(document, preview);
            PreviewHost.Content = preview.Content;
            // The source views are built when their tab is first shown (highlighting a large file takes time).
            _createFaml = () => CodeView.Create(document.SourceTruncated ? document.Faml + L("\n\n… (以降は省略)", "\n\n… (truncated)") : document.Faml, palette);
            _createXaml = () => document.Xaml != null
                ? CodeView.Create(document.Xaml, palette)
                : new TextBlock
                {
                    Text = document.TooLarge
                        ? L("ファイルが大きいため変換していません。", "The file is too large to convert.")
                        : L("FAML の構文エラーのため変換できません。", "The FAML cannot be converted because of a syntax error."),
                    Margin = new System.Windows.Thickness(12), Foreground = palette.Muted,
                };
            Tabs.SelectionChanged += (s, e) => { if (e.Source == Tabs) CreateSelected(); };
            Tabs.SelectedIndex = preview.Content != null ? 0 : 1;
            CreateSelected();
        }

        private System.Func<System.Windows.FrameworkElement> _createFaml, _createXaml;

        private void CreateSelected()
        {
            if (Tabs.SelectedIndex == 1 && _createFaml != null) { FamlHost.Content = _createFaml(); _createFaml = null; }
            if (Tabs.SelectedIndex == 2 && _createXaml != null) { XamlHost.Content = _createXaml(); _createXaml = null; }
        }

        /// <summary>Drops the previewed tree and documents (QuickLook may keep the viewer object briefly).</summary>
        public void Release()
        {
            _createFaml = _createXaml = null;
            PreviewHost.Content = null;
            FamlHost.Content = null;
            XamlHost.Content = null;
            DataContext = null;
        }
    }
}
