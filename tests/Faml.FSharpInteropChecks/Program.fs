namespace Faml.FSharpInteropChecks

open System
open System.Windows.Controls

type FSharpWindow() as this =
    inherit GeneratedView()
    do this.InitializeComponent()
    member this.MessageText = (this.FindName("Message") :?> TextBlock).Text

module Program =
    [<STAThread; EntryPoint>]
    let main _ =
        let window = FSharpWindow()
        if window.Title <> "F# host" || window.MessageText <> "C# generated view called from F#" then
            failwith "F# and FAML generated view mismatch"
        window.Close()
        printfn "F# WPF generated C# bridge checks passed."
        0
