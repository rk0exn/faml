module Faml.FSharpChecks.Program

open System
open System.Windows
open System.Windows.Controls
open System.Windows.Data
open System.Windows.Input
open System.Windows.Media
open System.Windows.Shell
open System.Windows.Threading

let check condition name = if not condition then failwithf "%s failed" name

/// Runs the dispatcher until it is idle (bindings, layout, deferred subtrees).
let pump () = Dispatcher.CurrentDispatcher.Invoke((fun () -> ()), DispatcherPriority.ContextIdle)

let textOf (items: ItemsControl) index =
    match items.ItemContainerGenerator.ContainerFromIndex(index) with
    | :? ContentPresenter as presenter when VisualTreeHelper.GetChildrenCount(presenter) > 0 ->
        match VisualTreeHelper.GetChild(presenter, 0) with
        | :? TextBlock as text -> text.Text
        | _ -> ""
    | _ -> ""

[<EntryPoint; STAThread>]
let main _ =
    // App.faml without code-behind: AppBase and App are generated; the constructor runs InitializeComponent.
    let app = App()
    check (app.ShutdownMode = ShutdownMode.OnExplicitShutdown) "Application property"
    check (app.Resources.GetType().Name = "FamlResources") "faml:Async: lazy application dictionary"
    let brush = app.Resources.["AppBrush"] :?> SolidColorBrush
    check (brush.Color = Colors.Orange && brush.IsFrozen) "faml:Async: entry built and frozen"
    let appText = app.Resources.["AppText"] :?> Style
    check (appText.IsSealed && (appText.Setters.[0] :?> Setter).Value = box brush) "faml:Async: style sealed, StaticResource to an entry"

    // MainWindow.faml with an F# code-behind (MainWindow.faml.fs) that overrides the handlers.
    let window = MainWindow()
    check (window.Title = "F# FAML" && window.Width = 420.5 && window.Height = 300.0) "Window properties"
    check (window.Message.Text = "Hello, @F#" && window.Message.FontWeight = FontWeights.Bold) "Escaped text and FontWeight"
    check (Object.ReferenceEquals(window.FindName("Action"), window.Action)) "Name scope"
    check (window.Top.Title.Text = "Header" && window.Top.Mark.Level = 7 && window.Top.Mark.Caption = "top") "User control without code-behind; run-time literals of a project type"
    check (window.Badge.Level = 3 && window.Badge.Caption = "new") "Project type: dependency and CLR property literals"
    check ((window.Badge.Background :?> SolidColorBrush).Color = Color.FromArgb(0xFFuy, 0x10uy, 0x20uy, 0x30uy)) "DynamicResource"
    check (window.Action.Margin = Thickness(2.0, 4.0, 2.0, 4.0)) "Style setter (StaticResource style)"
    check ((window.Action.Background :?> SolidColorBrush).Color = Color.FromArgb(0xFFuy, 0x10uy, 0x20uy, 0x30uy)) "Setter value from StaticResource"
    check (window.Inline.Inlines.Count = 3 && (window.Inline.Inlines.FirstInline :?> Documents.Run).Text = "Text ") "Inline content"
    check (DockPanel.GetDock(window.Top) = Dock.Top && Grid.GetColumn(window.Static) = 1) "Attached properties"
    check (window.Layout.ColumnDefinitions.[0].Width = GridLength.Auto && window.Layout.ColumnDefinitions.[1].Width = GridLength(2.0, GridUnitType.Star)) "Grid lengths"
    check (window.Static.Text = Environment.NewLine) "x:Static"
    check (window.Typed.Tag :?> Type = typeof<Badge> && window.Typed.HorizontalAlignment = HorizontalAlignment.Left) "x:Type and enum literal"
    check (window.Resources.GetType().Name = "FamlResources") "Lazy window resources"
    check ((window.Resources.["Gap"] :?> float) = 6.0) "Text content resource"

    // Events: Click (two elements, one handler), an EventSetter of a style, Loaded on the root.
    window.Action.RaiseEvent(RoutedEventArgs(Button.ClickEvent))
    window.Second.RaiseEvent(RoutedEventArgs(Button.ClickEvent))
    check (window.Clicks = 2) "Click handlers"
    window.Action.RaiseEvent(MouseEventArgs(Mouse.PrimaryDevice, 0, RoutedEvent = UIElement.MouseEnterEvent))
    check (window.Entered = 1) "EventSetter handler"

    window.Items.ItemsSource <- [| "alpha"; "beta" |]
    window.ShowActivated <- false
    window.ShowInTaskbar <- false
    window.Left <- -10000.0
    window.Show()
    pump ()
    check (window.LoadedCount = 1) "Loaded handler"
    check (window.Bound.Text = "[F# FAML]") "Binding: RelativeSource and StringFormat"
    check (window.Echo.Text = "Hello, @F#") "Binding: ElementName"
    check (window.Message.Margin = Thickness(6.0)) "Binding: Source StaticResource"
    check (textOf window.Items 0 = "ALPHA" && textOf window.Items 1 = "BETA") "DataTemplate with a converter of this project"
    window.Framed.ApplyTemplate() |> ignore
    let outer = window.Framed.Template.FindName("Outer", window.Framed) :?> Border
    check (outer.Opacity = 0.5) "Template trigger (TargetName)"
    check ((outer.BorderBrush :?> SolidColorBrush).Color = Colors.Red) "TemplateBinding"
    check ((outer.Child :?> Grid).ColumnDefinitions.Count = 2) "Template collections (per-instance initializer)"
    check ((window.Later.Content :? TextBlock) && Object.ReferenceEquals(window.Later.Content, window.Deferred) && window.Deferred.Text = "later") "faml:Defer"
    window.Title <- "Changed"
    pump ()
    check (window.Bound.Text = "[Changed]") "Binding update"

    // The markup of the C# runtime checks, compiled to F# (no code-behind): the same results.
    let chromeWindow = Faml.RuntimeChecks.ChromeWindow()
    let chrome = WindowChrome.GetWindowChrome(chromeWindow)
    check (not (isNull chrome) && chrome.CaptionHeight = 32.0 && chrome.GlassFrameThickness = Thickness(0.0) && chrome.UseAeroCaptionButtons) "WindowChrome property element"
    let grid = chromeWindow.Content :?> Grid
    check (grid.Children.Count = 2 && Object.ReferenceEquals(grid.Children.[0], chromeWindow.Message)) "Named element"
    check (chromeWindow.Lines.Text = "first line\nsecond line") "Line break inside a literal attribute value"
    let toolTip = BindingOperations.GetBindingExpression(chromeWindow.Lines, FrameworkElement.ToolTipProperty)
    check (not (isNull toolTip) && toolTip.ParentBinding.Path.Path = "Title") "Line breaks inside a markup extension"
    check (chromeWindow.Message.Text = "Hello @@test") "Escaped text"
    let resourcesWindow = Faml.RuntimeChecks.ResourcesWindow()
    check ((resourcesWindow.Resources.["Size"] :?> float) = 14.0) "Text content resource"
    let accent = resourcesWindow.Plain.Background :?> SolidColorBrush
    check (resourcesWindow.Plain.Padding = Thickness(7.0) && accent.Color = Color.FromRgb(0x00uy, 0x78uy, 0xD4uy)) "Implicit style with BasedOn and StaticResource"
    let palette = resourcesWindow.Resources.["Palette"] :?> ResourceDictionary
    check (palette.Values |> Seq.cast<obj> |> Seq.forall (fun v -> v :? SolidColorBrush)) "Values of a lazy dictionary are created values"
    resourcesWindow.Templated.ApplyTemplate() |> ignore
    let root = resourcesWindow.Templated.Template.FindName("Root", resourcesWindow.Templated) :?> Grid
    check (not (isNull root) && root.ColumnDefinitions.Count = 2 && root.ColumnDefinitions.[0].Width = GridLength(20.0)) "Template collections"

    resourcesWindow.Close()
    chromeWindow.Close()
    window.Close()
    printfn "F# FAML checks passed."
    0
