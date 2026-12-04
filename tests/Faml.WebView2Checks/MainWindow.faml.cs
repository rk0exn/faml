using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Faml.WebView2Checks;

/// <summary>Records the events wired in MainWindow.faml so Program can await them.</summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    public sealed class Probe
    {
        public TaskCompletionSource<CoreWebView2InitializationCompletedEventArgs> Initialized { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Navigations;
        public TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs> Navigation { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Message { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Probe Hwnd { get; } = new();
    public Probe Composition { get; } = new();

    private void OnHwndInitialized(object? sender, CoreWebView2InitializationCompletedEventArgs e) => Hwnd.Initialized.TrySetResult(e);
    private void OnHwndNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) { Hwnd.Navigations++; Hwnd.Navigation.TrySetResult(e); }
    private void OnHwndWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => Hwnd.Message.TrySetResult(e.TryGetWebMessageAsString());
    private void OnCompositionInitialized(object? sender, CoreWebView2InitializationCompletedEventArgs e) => Composition.Initialized.TrySetResult(e);
    private void OnCompositionNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) { Composition.Navigations++; Composition.Navigation.TrySetResult(e); }
    private void OnCompositionWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e) => Composition.Message.TrySetResult(e.TryGetWebMessageAsString());
}
