using System;
using System.Media;
using System.Windows;
using TaskManager.Core.Services;

namespace TaskManager;

// Shared by MessageDialog.faml and MessageDialog.xaml: the themed replacement for MessageBox (see DesktopService).
public partial class MessageDialog : Window
{
    public MessageDialog() => InitializeComponent();

    /// <summary>Shows the dialog modally over <paramref name="owner"/>; true when the primary button was chosen.</summary>
    public static bool Show(Window? owner, DialogRequest request)
    {
        var dialog = new MessageDialog { Title = request.Title };
        if (owner is { IsLoaded: true }) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.TitleText.Text = request.Title;

        // First line: the heading; the rest: details (as MessageBox shows one block of text).
        string message = request.Message.Replace("\r\n", "\n");
        int split = message.IndexOf('\n');
        dialog.HeadingText.Text = split < 0 ? message : message[..split];
        dialog.DetailText.Text = split < 0 ? "" : message[(split + 1)..].Trim();
        dialog.DetailText.Visibility = dialog.DetailText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        bool error = request.Kind == DialogKind.Error;
        dialog.IconGlyph.Text = error ? "" : "";   // ErrorBadge / Warning (Segoe Fluent Icons, MDL2 Assets)
        dialog.IconGlyph.SetResourceReference(ForegroundProperty, error ? "Danger" : "Warning");

        dialog.PrimaryButton.Content = request.PrimaryText;
        if (request.Destructive)
        {
            dialog.PrimaryButton.SetResourceReference(BackgroundProperty, "Danger");
            dialog.PrimaryButton.SetResourceReference(BorderBrushProperty, "Danger");
            dialog.PrimaryButton.SetResourceReference(ForegroundProperty, "Danger.Foreground");
        }
        if (request.SecondaryText is { } secondary) dialog.SecondaryButton.Content = secondary;
        else
        {
            // One button (errors): it also answers Esc.
            dialog.SecondaryButton.Visibility = Visibility.Collapsed;
            dialog.PrimaryButton.IsCancel = true;
        }

        (error ? SystemSounds.Hand : SystemSounds.Exclamation).Play();
        return dialog.ShowDialog() == true;
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
