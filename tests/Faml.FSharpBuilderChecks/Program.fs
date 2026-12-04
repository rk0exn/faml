namespace Faml.FSharpBuilderChecks

open System
open System.Windows
open System.Windows.Controls
open System.Windows.Threading

type SampleWindow() as this =
    inherit Window()
    let names = SampleWindowFaml.initialize this
    member _.Names = names

module Program =
    [<EntryPoint; STAThread>]
    let main _ =
        let window = new SampleWindow()
        window.DataContext <- window
        Dispatcher.CurrentDispatcher.Invoke((fun () -> ()), DispatcherPriority.ContextIdle) |> ignore
        if window.Title <> "F# FAML" || window.Width <> 300.5 then failwith "window properties"
        if window.Names.Message.Text <> "Hello, @@FAML" then failwith "escaped text"
        if window.Names.Bound.Text <> "F# FAML" then failwith "binding"
        if Grid.GetRow(window.Names.Bound) <> 1 then failwith "attached property"
        if not (Object.ReferenceEquals(window.FindName("ActionButton"), window.Names.ActionButton)) then failwith "namescope"
        if (window.Content :?> StackPanel).Children.Count <> 3 then failwith "children"
        window.Close()
        printfn "F# FAML builder checks passed."
        0
