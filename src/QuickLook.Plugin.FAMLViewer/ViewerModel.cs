using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;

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
                details.Append(" · 要素 ").Append(document.Elements.ToString("N0", CultureInfo.CurrentCulture))
                       .Append(" · Binding ").Append(document.Bindings.ToString("N0", CultureInfo.CurrentCulture));
            details.Append(" · ").Append(Size(document.Length));
            Details = details.ToString();
            AsyncVisibility = document.AsyncResources ? Visibility.Visible : Visibility.Collapsed;
            DeferVisibility = document.Deferred > 0 ? Visibility.Visible : Visibility.Collapsed;
            DeferText = "faml:Defer × " + document.Deferred;

            int removed = preview.Sanitized?.Removed.Count ?? 0;
            var notice = new StringBuilder();
            if (preview.Content != null && removed > 0) notice.Append($"安全のため {removed} 件の要素・属性を除外して表示しています (詳細は「情報」タブ)。");
            if (preview.Content != null && preview.AppResourcesApplied) notice.Append(notice.Length > 0 ? " " : "").Append("同じフォルダーの App.faml のリソースを適用しています。");
            if (preview.Content != null) notice.Append(notice.Length > 0 ? " " : "").Append("Binding はデータなしで表示しています。");
            Notice = notice.ToString();
            NoticeVisibility = Notice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            PreviewMessage = preview.Message ?? "";
            PreviewMessageVisibility = preview.Content == null ? Visibility.Visible : Visibility.Collapsed;

            var info = new StringBuilder();
            info.AppendLine($"パス          {document.Path}");
            info.AppendLine($"サイズ        {document.Length:N0} バイト");
            info.AppendLine($"ルート要素    {(document.RootName.Length > 0 ? document.RootName : "—")}");
            info.AppendLine($"x:Class       {(document.ClassName.Length > 0 ? document.ClassName : "—")}");
            if (document.ConversionError == null)
            {
                info.AppendLine($"要素          {document.Elements:N0}");
                info.AppendLine($"Binding       {document.Bindings:N0} (うち FAML 形式 @!Binding {document.FamlBindings:N0})");
                info.AppendLine($"faml:Defer    {document.Deferred:N0}");
                info.AppendLine($"faml:Async    {(document.AsyncResources ? "あり (Application.Resources をバックグラウンドで構築)" : "なし")}");
            }
            else info.AppendLine($"構文エラー    {document.ConversionError}");
            InfoText = info.ToString().TrimEnd();
            RemovedText = removed == 0 ? "なし" : string.Join(Environment.NewLine, preview.Sanitized.Removed.Take(200).Select(r => "• " + r))
                + (removed > 200 ? $"{Environment.NewLine}… ほか {removed - 200} 件" : "");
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

        private static string Size(long bytes) =>
            bytes >= 1 << 20 ? (bytes / 1048576.0).ToString("0.0 MB", CultureInfo.CurrentCulture) : (bytes / 1024.0).ToString("0.0 KB", CultureInfo.CurrentCulture);
    }
}
