using System;
using System.Diagnostics;
using System.Windows;

namespace TaskManager.Core.Services;

/// <summary>User interaction the view models need, behind an interface so they stay free of UI types.</summary>
public interface IDesktopService
{
    /// <summary>Asks for confirmation of a destructive action; true when the user confirms.</summary>
    bool Confirm(string message, string title, string confirmText = "OK");
    void ShowError(string message, string title);
    void SetClipboardText(string text);
    void ShowInExplorer(string path);
}

public enum DialogKind { Warning, Error }

/// <summary>A message for the application's dialog (first line of <see cref="Message"/>: the heading).</summary>
public sealed record DialogRequest(DialogKind Kind, string Title, string Message, string PrimaryText, string? SecondaryText, bool Destructive);

/// <summary>
/// Desktop integration. Messages go to the application's own themed dialog (MessageDialog, written in FAML / XAML),
/// supplied by the app because TaskManager.Core does not know its windows; there is no MessageBox.
/// </summary>
public sealed class DesktopService(Func<DialogRequest, bool> showDialog) : IDesktopService
{
    public bool Confirm(string message, string title, string confirmText = "OK") =>
        showDialog(new DialogRequest(DialogKind.Warning, title, message, confirmText, "キャンセル", Destructive: true));

    public void ShowError(string message, string title) =>
        showDialog(new DialogRequest(DialogKind.Error, title, message, "閉じる", null, Destructive: false));

    // The clipboard can be held by another process (clipboard managers, remote desktop): retried briefly, then reported.
    public void SetClipboardText(string text)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetDataObject(text, copy: true); return; }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                if (attempt < 4) { System.Threading.Thread.Sleep(50); continue; }
                ShowError($"クリップボードにコピーできませんでした (他のアプリケーションが使用中です)。\n{ex.Message}", "コピー");
                return;
            }
        }
    }

    public void ShowInExplorer(string path)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        start.ArgumentList.Add("/select," + path);
        Process.Start(start)?.Dispose();
    }
}
