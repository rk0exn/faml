using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.PlatformUI;
using static FamlText;

namespace Faml.VisualStudio
{
    /// <summary>
    /// "FAML WPF Application": which .NET the new project uses (its target framework and the FAML tools,
    /// FamlToolDotNetVersion). A .NET whose SDK is not installed can still be chosen; the dialog says it is needed.
    /// </summary>
    internal sealed class FamlDotNetDialog : DialogWindow
    {
        private readonly RadioButton _net11, _net10;

        public FamlDotNetDialog(int preselected, bool hasSdk10, bool hasSdk11)
        {
            Title = L("FAML WPF アプリケーション", "FAML WPF Application");
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            HasMinimizeButton = false;
            HasMaximizeButton = false;

            var panel = new StackPanel { Margin = new Thickness(16), MinWidth = 380 };
            panel.Children.Add(new TextBlock { Text = L("このプロジェクトで使う .NET のバージョンを選択してください。", "Choose the .NET version for this project."), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(new TextBlock
            {
                Text = L("ターゲット フレームワークと、FAML コンパイラおよびソース ジェネレーターの .NET (FamlToolDotNetVersion) になります。あとでプロジェクト ファイルで変更できます。",
                    "It becomes the target framework and the .NET of the FAML compiler and source generator (FamlToolDotNetVersion). You can change it later in the project file."),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 380, Margin = new Thickness(0, 0, 0, 12),
            });
            _net11 = Option(".NET 11 (net11.0-windows)", hasSdk11);
            _net10 = Option(".NET 10 (net10.0-windows)", hasSdk10);
            panel.Children.Add(_net11);
            panel.Children.Add(_net10);
            (preselected == 10 ? _net10 : _net11).IsChecked = true;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var ok = new Button { Content = L("作成", "Create"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
            ok.Click += (s, e) => DialogResult = true;
            var cancel = new Button { Content = L("キャンセル", "Cancel"), IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 2, 8, 2) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            Content = panel;
        }

        public int SelectedDotNet => _net10.IsChecked == true ? 10 : 11;

        private static RadioButton Option(string label, bool hasSdk) => new RadioButton
        {
            GroupName = "FamlDotNet",
            Margin = new Thickness(0, 0, 0, 6),
            Content = hasSdk ? label : label + L(" — SDK がインストールされていません (ビルドに必要です)", " — its SDK is not installed (needed to build)"),
        };
    }
}
