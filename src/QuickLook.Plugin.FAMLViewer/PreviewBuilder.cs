using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Xml.Linq;
using Faml.VisualStudio;
using static FamlText;

namespace QuickLook.Plugin.FAMLViewer
{
    /// <summary>The preview of a document: a rendered element (or resource gallery), or a message.</summary>
    public sealed class PreviewResult
    {
        public FrameworkElement Content { get; set; }
        public string Message { get; set; }
        public SanitizedXaml Sanitized { get; set; }
        public bool AppResourcesApplied { get; set; }
    }

    internal static class PreviewBuilder
    {
        public static PreviewResult Build(FamlDocument document, Palette palette)
        {
            if (document.TooLarge) return new PreviewResult { Message = L("ファイルが大きいため、プレビューは省略しました (ソースは FAML タブで表示できます)。", "The file is too large to preview (the source is shown on the FAML tab).") };
            if (document.ConversionError != null) return new PreviewResult { Message = L("FAML の構文エラーのため、プレビューできません。\n", "The FAML cannot be previewed because of a syntax error.\n") + document.ConversionError };
            var result = new PreviewResult();
            try
            {
                XElement appResources = null;
                var appRemoved = new List<string>();
                if (!document.IsApplication && !document.IsResourceDictionary)
                {
                    appResources = SiblingApplicationResources(document.Path, appRemoved);
                    result.AppResourcesApplied = appResources != null;
                }
                result.Sanitized = SafeXamlPreview.Sanitize(FamlDocument.Parse(document.Xaml), appResources, document.FamlLine);
                // What was removed from the App.faml resources is part of what the preview leaves out.
                foreach (var removed in appRemoved) result.Sanitized.Removed.Add("App.faml: " + removed);
                object loaded = SafeXamlPreview.Load(result.Sanitized);
                FrameworkElement content = loaded is ResourceDictionary dictionary
                    ? Gallery(dictionary, palette, document.IsApplication ? L("アプリケーション リソース", "Application resources") : L("リソース ディクショナリ", "Resource dictionary"))
                    : loaded is FrameworkElement element ? Frame(element, result.Sanitized)
                    : null;
                if (content == null) return new PreviewResult { Message = L($"{loaded?.GetType().Name ?? "このドキュメント"} は表示できる要素ではありません。", $"{loaded?.GetType().Name ?? "This document"} is not an element that can be displayed."), Sanitized = result.Sanitized };
                // Isolated from QuickLook: no inherited data context, no input (popups, tooltips, menus, focus).
                content.DataContext = null;
                content.IsHitTestVisible = false;
                content.Focusable = false;
                KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.None);
                KeyboardNavigation.SetDirectionalNavigation(content, KeyboardNavigationMode.None);
                // Apply templates and lay out once now, so errors surface here and not later on QuickLook's dispatcher.
                content.Measure(new Size(4000, 4000));
                content.Arrange(new Rect(content.DesiredSize));
                content.UpdateLayout();
                result.Content = content;
            }
            catch (PreviewRejectedException ex)
            {
                result.Content = null;
                result.Message = ex.Message;
            }
            catch (Exception ex)
            {
                result.Content = null;
                result.Message = L("このドキュメントはプレビューで読み込めませんでした (ソースは FAML / XAML タブで表示できます)。\n",
                    "This document could not be loaded for the preview (the source is shown on the FAML / XAML tabs).\n") + Describe(ex);
            }
            return result;
        }

        // The App.faml next to the file supplies the application resources (styles, brushes) the window uses.
        private static XElement SiblingApplicationResources(string path, List<string> removed)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                var app = Directory.EnumerateFiles(directory, "*.faml")
                    .Where(f => !string.Equals(f, path, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(f).StartsWith("App", StringComparison.OrdinalIgnoreCase))
                    .Take(4).FirstOrDefault(f => new FileInfo(f).Length < FamlDocument.MaxPreviewLength && FamlDocument.ReadText(f, FamlDocument.MaxPreviewLength, out _).Contains("<Application"));
                if (app == null) return null;
                var conversion = FamlXamlSyntax.Convert(FamlDocument.ReadText(app, FamlDocument.MaxPreviewLength, out _));
                return SafeXamlPreview.ApplicationResources(FamlDocument.Parse(conversion.Xaml), removed);
            }
            catch (Exception) { return null; }   // the window is still previewed, without them
        }

        // A window-like frame (title bar, caption glyphs, shadow) around the content, scaled down to fit.
        private static FrameworkElement Frame(FrameworkElement content, SanitizedXaml sanitized)
        {
            double width = !double.IsNaN(sanitized.Width) ? sanitized.Width : sanitized.WasWindow ? 800 : double.NaN;
            double height = !double.IsNaN(sanitized.Height) ? sanitized.Height : sanitized.WasWindow ? 450 : double.NaN;
            var surface = new Border { Background = Brushes.White, Child = content, ClipToBounds = true, Width = width, Height = height, MinWidth = 160, MinHeight = 40 };
            TextElement.SetForeground(surface, Brushes.Black);
            TextElement.SetFontFamily(surface, new FontFamily("Segoe UI"));
            TextElement.SetFontSize(surface, 12);
            TextElement.SetFontWeight(surface, FontWeights.Normal);
            var dock = new DockPanel();
            if (sanitized.WasWindow)
            {
                var caption = new DockPanel { Height = 30, Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3)) };
                var glyphs = new TextBlock { Text = "—     ☐     ✕", Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), FontSize = 11 };
                DockPanel.SetDock(glyphs, Dock.Right);
                caption.Children.Add(glyphs);
                caption.Children.Add(new TextBlock { Text = sanitized.Title ?? sanitized.ClassName ?? "", Foreground = Brushes.Black, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                DockPanel.SetDock(caption, Dock.Top);
                dock.Children.Add(caption);
            }
            dock.Children.Add(surface);
            var frame = new Border
            {
                Child = dock, Background = Brushes.White, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
                CornerRadius = new CornerRadius(sanitized.WasWindow ? 6 : 2), Margin = new Thickness(16), SnapsToDevicePixels = true,
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.25 },
            };
            // Isolated from QuickLook's own implicit styles (they hid buttons in the preview, for example).
            return new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = frame, Resources = SafeXamlPreview.IsolationStyles() };
        }

        // Application / ResourceDictionary: each resource as a card (brush swatches, styled sample controls).
        private static FrameworkElement Gallery(ResourceDictionary dictionary, Palette palette, string title)
        {
            var panel = new StackPanel { Margin = new Thickness(8) };
            AddSection(panel, dictionary, palette, title, 0);
            panel.Resources = SafeXamlPreview.IsolationStyles();   // samples use the document's styles, not QuickLook's
            return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }

        private static void AddSection(StackPanel panel, ResourceDictionary dictionary, Palette palette, string title, int depth)
        {
            panel.Children.Add(new TextBlock { Text = L($"{title} ({dictionary.Count} 件)", $"{title} ({dictionary.Count})"), FontSize = depth == 0 ? 15 : 13, FontWeight = FontWeights.SemiBold, Foreground = palette.Text, Margin = new Thickness(0, depth == 0 ? 0 : 14, 0, 8) });
            var wrap = new WrapPanel();
            var nested = new List<KeyValuePair<string, ResourceDictionary>>();
            foreach (var entry in dictionary.Keys.Cast<object>().Select(k => new { Key = k, Value = dictionary[k] })
                         .OrderBy(e => Order(e.Value)).ThenBy(e => KeyText(e.Key), StringComparer.OrdinalIgnoreCase))
            {
                if (entry.Value is ResourceDictionary child) { nested.Add(new KeyValuePair<string, ResourceDictionary>(KeyText(entry.Key), child)); continue; }
                wrap.Children.Add(Card(KeyText(entry.Key), entry.Value, palette));
            }
            panel.Children.Add(wrap);
            foreach (var merged in dictionary.MergedDictionaries) AddSection(panel, merged, palette, L("統合されたディクショナリ", "Merged dictionary"), depth + 1);
            foreach (var pair in nested) AddSection(panel, pair.Value, palette, pair.Key, depth + 1);
        }

        private static int Order(object value) => value is Brush ? 0 : value is Style ? 1 : value is FrameworkTemplate ? 2 : 3;
        private static string KeyText(object key) => key is Type type ? "{x:Type " + type.Name + "}" : key?.ToString() ?? "";

        private static FrameworkElement Card(string key, object value, Palette palette)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = key, FontWeight = FontWeights.SemiBold, Foreground = palette.Text, TextTrimming = TextTrimming.CharacterEllipsis });
            string kind = value is Style s ? $"Style ({s.TargetType?.Name})" : value?.GetType().Name ?? "null";
            stack.Children.Add(new TextBlock { Text = kind, Foreground = palette.Muted, FontSize = 11, Margin = new Thickness(0, 1, 0, 6) });
            var sample = Sample(value, key);
            if (sample != null) stack.Children.Add(sample);
            return new Border
            {
                Child = stack, Width = 200, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(10), CornerRadius = new CornerRadius(6),
                Background = palette.Code, BorderBrush = palette.Border, BorderThickness = new Thickness(1),
            };
        }

        private static FrameworkElement Sample(object value, string key)
        {
            try
            {
                if (value is SolidColorBrush solid)
                    return Row(new Border { Width = 40, Height = 22, Background = solid, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) },
                        solid.Color.ToString());
                if (value is Brush brush) return new Border { Height = 22, Background = brush, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
                if (value is Style style && style.TargetType != null && typeof(FrameworkElement).IsAssignableFrom(style.TargetType)
                    && !style.TargetType.IsAbstract && style.TargetType.GetConstructor(Type.EmptyTypes) != null && Array.IndexOf(SampleTypes, style.TargetType) >= 0)
                {
                    var element = (FrameworkElement)Activator.CreateInstance(style.TargetType);
                    if (element is ContentControl content) content.Content = L("サンプル", "Sample");
                    if (element is TextBlock text) text.Text = L("サンプル テキスト Aa", "Sample text Aa");
                    if (element is TextBox box) box.Text = L("入力", "Input");
                    if (element is ItemsControl items && !(element is TabControl)) { items.Items.Add(L("項目 1", "Item 1")); items.Items.Add(L("項目 2", "Item 2")); if (element is Selector selector) selector.SelectedIndex = 0; }
                    if (element is RangeBase range) { range.Maximum = 100; range.Value = 60; }
                    if (element is Border border) { border.MinHeight = 30; border.Child = new TextBlock { Text = "Border", Margin = new Thickness(4) }; }
                    element.Style = style;
                    element.HorizontalAlignment = HorizontalAlignment.Left;
                    element.MaxWidth = 176;
                    var host = new Border { Background = Brushes.White, Padding = new Thickness(6), CornerRadius = new CornerRadius(4), Child = element };
                    TextElement.SetForeground(host, Brushes.Black);
                    return host;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static readonly Type[] SampleTypes =
        {
            typeof(Button), typeof(ToggleButton), typeof(CheckBox), typeof(RadioButton), typeof(RepeatButton), typeof(TextBlock), typeof(TextBox), typeof(Label),
            typeof(ComboBox), typeof(ListBox), typeof(ProgressBar), typeof(Slider), typeof(Border), typeof(GroupBox), typeof(Expander), typeof(PasswordBox),
        };

        private static FrameworkElement Row(FrameworkElement left, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(left);
            row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11 });
            return row;
        }

        private static string Describe(Exception ex)
        {
            while (ex.InnerException != null && ex is System.Reflection.TargetInvocationException) ex = ex.InnerException;
            return ex.GetType().Name + ": " + ex.Message;
        }
    }
}
