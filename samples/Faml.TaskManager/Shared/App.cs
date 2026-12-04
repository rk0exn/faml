using System;
using System.Windows;
using TaskManager.Core.Services;

namespace TaskManager;

// Shared by the FAML build (App.faml) and the XAML build (App.xaml): identical startup code for both.
public partial class App : Application
{
    public App()
    {
        StartupProbe.AppCreated(Environment.GetCommandLineArgs());
        // An unexpected error in a command is reported and the application keeps running.
        DispatcherUnhandledException += (_, e) =>
        {
            if (MainWindow is not { IsLoaded: true }) return;   // during startup: let it fail visibly
            e.Handled = true;
            MessageDialog.Show(MainWindow, new DialogRequest(DialogKind.Error, "エラー", $"予期しないエラーが発生しました。\n{e.Exception.GetType().Name}: {e.Exception.Message}", "閉じる", null, Destructive: false));
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupProbe.StartupBegins();
        base.OnStartup(e);
        IconFont.Apply(Resources);   // Segoe Fluent Icons > Segoe MDL2 Assets > none (icons hidden)
        // Follows the Windows app mode unless --theme light|dark is given; switchable at run time.
        int option = Array.IndexOf(e.Args, "--theme");
        var theme = option >= 0 && option + 1 < e.Args.Length && Enum.TryParse<AppTheme>(e.Args[option + 1], true, out var requested) ? requested : ThemeService.SystemTheme;
        ThemeService.Instance.Apply(theme);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
