using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using static FamlText;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>What ViewerPanel.faml binds to (computed once per file).</summary>
    public sealed class ViewerModel
    {
        public ViewerModel(FamlDocument document, PreviewResult preview)
        {
            Heading = System.IO.Path.GetFileName(document.Path);
            var details = new StringBuilder();
            details.Append(document.RootName.Length > 0 ? document.RootName : "FAML");
            if (document.ClassName.Length > 0) details.Append(" · ").Append(document.ClassName);
            if (document.ConversionError == null)
                details.Append(L(" · 要素 ", " · Elements ")).Append(document.Elements.ToString("N0", CultureInfo.CurrentCulture))
                       .Append(" · Binding ").Append(document.Bindings.ToString("N0", CultureInfo.CurrentCulture));
            details.Append(" · ").Append(Size(document.Length));
            Details = details.ToString();
            AsyncVisibility = document.AsyncResources ? Visibility.Visible : Visibility.Collapsed;
            DeferVisibility = document.Deferred > 0 ? Visibility.Visible : Visibility.Collapsed;
            DeferText = "faml:Defer × " + document.Deferred;

            int removed = preview.Sanitized?.Removed.Count ?? 0;
            var notice = new StringBuilder();
            if (preview.Content != null && removed > 0)
                notice.Append(L($"安全のため {removed} 件の要素・属性を除外して表示しています (詳細は「情報」タブ)。",
                                $"For safety, {removed} element(s) or attribute(s) are left out of the preview (details on the Info tab)."));
            if (preview.Content != null && preview.AppResourcesApplied)
                notice.Append(notice.Length > 0 ? " " : "").Append(L("同じフォルダーの App.faml のリソースを適用しています。", "The resources of App.faml in the same folder are applied."));
            if (preview.Content != null) notice.Append(notice.Length > 0 ? " " : "").Append(L("Binding はデータなしで表示しています。", "Bindings are shown without data."));
            Notice = notice.ToString();
            NoticeVisibility = Notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            PreviewMessage = preview.Message ?? "";
            PreviewMessageVisibility = preview.Content == null ? Visibility.Visible : Visibility.Collapsed;

            // Labels padded so the values line up (a Japanese character is two columns wide in the monospaced font).
            var info = new StringBuilder();
            info.AppendLine(L("パス          ", "Path          ") + document.Path);
            info.AppendLine(L($"サイズ        {document.Length:N0} バイト", $"Size          {document.Length:N0} bytes"));
            info.AppendLine(L("ルート要素    ", "Root element  ") + (document.RootName.Length > 0 ? document.RootName : "—"));
            info.AppendLine($"x:Class       {(document.ClassName.Length > 0 ? document.ClassName : "—")}");
            if (document.ConversionError == null)
            {
                info.AppendLine(L($"要素          {document.Elements:N0}", $"Elements      {document.Elements:N0}"));
                info.AppendLine(L($"Binding       {document.Bindings:N0} (うち FAML 形式 @!Binding {document.FamlBindings:N0})",
                                  $"Binding       {document.Bindings:N0} ({document.FamlBindings:N0} in the FAML form @!Binding)"));
                info.AppendLine($"faml:Defer    {document.Deferred:N0}");
                info.AppendLine("faml:Async    " + (document.AsyncResources
                    ? L("あり (Application.Resources をバックグラウンドで構築)", "yes (Application.Resources built in the background)")
                    : L("なし", "no")));
            }
            else info.AppendLine(L("構文エラー    ", "Syntax error  ") + document.ConversionError);
            InfoText = info.ToString().TrimEnd();
            RemovedText = removed == 0 ? L("なし", "None") : string.Join(Environment.NewLine, preview.Sanitized.Removed.Take(200).Select(r => "• " + r))
                + (removed > 200 ? Environment.NewLine + L($"… ほか {removed - 200} 件", $"… and {removed - 200} more") : "");
        }

        public string Heading { get; }
        public string Details { get; }
        public Visibility AsyncVisibility { get; }
        public Visibility DeferVisibility { get; }
        public string DeferText { get; }
        public string Notice { get; }
        public Visibility NoticeVisibility { get; }
        public string PreviewMessage { get; }
        public Visibility PreviewMessageVisibility { get; }
        public string InfoText { get; }
        public string RemovedText { get; }

        // The fixed texts of ViewerPanel.faml, in the viewer's language.
        public string PreviewTab { get; } = L("プレビュー", "Preview");
        public string XamlTab { get; } = L("XAML (変換後)", "XAML (converted)");
        public string InfoTab { get; } = L("情報", "Info");
        public string DocumentTitle { get; } = L("ドキュメント", "Document");
        public string RemovedTitle { get; } = L("プレビューで除外した内容", "Left out of the preview");
        public string SafetyTitle { get; } = L("プレビューの安全性", "Preview safety");
        public string SafetyText { get; } = L(
            "プレビューは QuickLook の中でドキュメントを読み込むため、WPF の表示用の型だけを許可し、コードを実行し得るもの (イベント ハンドラー、x:Class、x:Code、x:Static、データ プロバイダー、独自の型) と、外部のファイル・URL・ネットワーク共有を参照するもの (画像やフォントのソース、リンク先など) を取り除いてから表示します。独自のコントロールは名前付きの枠で表示します。Binding はデータなしで表示します。",
            "The preview loads the document inside QuickLook, so it allows only WPF's display types and removes, before showing it, anything that could run code (event handlers, x:Class, x:Code, x:Static, data providers, custom types) and anything that refers to external files, URLs or network shares (image and font sources, link targets and so on). Custom controls are shown as labelled boxes. Bindings are shown without data.");

        private static string Size(long bytes) =>
            bytes >= 1 << 20 ? (bytes / 1048576.0).ToString("0.0 MB", CultureInfo.CurrentCulture) : (bytes / 1024.0).ToString("0.0 KB", CultureInfo.CurrentCulture);
    }
}
