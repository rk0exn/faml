using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Faml.WebView2Checks;

public static class Program
{
    private const string Page = """
        <!doctype html><html><head><title>FAML page</title>
        <style>html,body{margin:0;height:100%;background:rgb(255,0,0)}</style></head>
        <body><h1 id="t">FAML</h1><script>window.chrome.webview.postMessage('ready:' + document.title);</script></body></html>
        """;

    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int exitCode = 1;
        app.Startup += async (_, _) =>
        {
            var window = new MainWindow { Left = 0, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                Check(window.HwndView.ZoomFactor == 1.25 && window.CompositionView.ZoomFactor == 1.25, "ZoomFactor literal");
                Check(window.HwndView.Source == new Uri("about:blank") && window.CompositionView.Source == new Uri("about:blank"), "Source literal (Uri)");
                Check(window.HwndView.CreationProperties?.Language == "ja-JP" && window.CompositionView.CreationProperties?.Language == "ja-JP", "CreationProperties property element");
                window.Show();
                await Verify("WebView2 (HwndHost)", window.HwndView, window.Hwnd, view => CapturePreview(view.CoreWebView2));
                await Verify("WebView2CompositionControl", window.CompositionView, window.Composition, _ => RenderComposition(window.CompositionView));
                Console.WriteLine("WebView2 FAML checks passed (WebView2 and WebView2CompositionControl).");
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); }
            finally { window.Close(); app.Shutdown(exitCode); }
        };
        app.Run();
        return exitCode;
    }

    private static async Task Verify<TView>(string label, TView view, MainWindow.Probe probe, Func<TView, Task<Color>> centerColor) where TView : class
    {
        dynamic v = view;
        var init = await Timeout(probe.Initialized.Task, label + " CoreWebView2InitializationCompleted");
        Check(init.IsSuccess, $"{label}: initialization ({init.InitializationException})");
        await Timeout(probe.Navigation.Task, label + " initial navigation of Source=about:blank");
        CoreWebView2 core = v.CoreWebView2;
        string language = await core.ExecuteScriptAsync("navigator.language");
        Check(language.Trim('"').StartsWith("ja", StringComparison.OrdinalIgnoreCase), $"{label}: CreationProperties.Language reached the browser ({language})");

        probe.Navigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.Message = new(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigateToString(Page);
        var nav = await Timeout(probe.Navigation.Task, label + " NavigationCompleted");
        Check(nav.IsSuccess, $"{label}: navigation succeeded ({nav.WebErrorStatus})");
        string message = await Timeout(probe.Message.Task, label + " WebMessageReceived");
        Check(message == "ready:FAML page", $"{label}: web message ({message})");
        string text = await core.ExecuteScriptAsync("document.getElementById('t').textContent");
        Check(text == "\"FAML\"", $"{label}: ExecuteScriptAsync ({text})");
        Check(Math.Abs(core.Environment.BrowserVersionString.Length) > 0, $"{label}: browser version");

        Color color = default;
        for (int i = 0; i < 40; i++)
        {
            color = await centerColor(view);
            if (color.R > 200 && color.G < 60 && color.B < 60) break;
            await Task.Delay(250);
        }
        Check(color.R > 200 && color.G < 60 && color.B < 60, $"{label}: rendered page is red at the center ({color})");
        Console.WriteLine($"  {label}: OK (runtime {core.Environment.BrowserVersionString}, navigations {probe.Navigations}, center {color})");
    }

    // The HwndHost-based WebView2 renders outside WPF, so its pixels are read with CoreWebView2.CapturePreviewAsync.
    private static async Task<Color> CapturePreview(CoreWebView2 core)
    {
        using var stream = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        stream.Position = 0;
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return Center(frame);
    }

    // WebView2CompositionControl presents browser frames to WPF through a D3DImage inside its template. The pixels
    // WPF composes are read from that D3DImage's back buffer (D3DImage.CopyBackBuffer, which WPF itself uses for
    // software rendering; invoked by reflection because it is protected internal).
    private static Task<Color> RenderComposition(WebView2CompositionControl control)
    {
        var image = FindVisual<System.Windows.Controls.Image>(control) ?? throw new Exception("WebView2CompositionControl has no Image in its visual tree.");
        if (image.Source is not System.Windows.Interop.D3DImage d3d) throw new Exception("WebView2CompositionControl does not present through a D3DImage.");
        var copy = typeof(System.Windows.Interop.D3DImage).GetMethod("CopyBackBuffer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var bitmap = copy.Invoke(d3d, null) as BitmapSource;
        return Task.FromResult(bitmap is null ? default : Center(bitmap));
    }

    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisual<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static Color Center(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        converted.CopyPixels(new Int32Rect(converted.PixelWidth / 2, converted.PixelHeight * 3 / 4, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    private static async Task<T> Timeout<T>(Task<T> task, string what)
    {
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(60))) != task) throw new TimeoutException(what);
        return await task;
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new Exception("check failed: " + what);
    }
}
