namespace Faml.FSharpChecks

open System
open System.Globalization
open System.Windows
open System.Windows.Controls
open System.Windows.Data

/// A converter of this project (the build does not know its type: the generated F# binds it).
type UpperConverter() =
    interface IValueConverter with
        member _.Convert(value, _, _, _) = box ((string value).ToUpperInvariant())
        member _.ConvertBack(value, _, _, _) = value

/// A control of this project with a dependency property and a CLR property (literals converted at run time).
type Badge() =
    inherit Border()
    static let levelProperty = DependencyProperty.Register("Level", typeof<int>, typeof<Badge>, PropertyMetadata(0))
    static member LevelProperty = levelProperty
    member this.Level with get () = this.GetValue(levelProperty) :?> int and set (v: int) = this.SetValue(levelProperty, box v)
    member val Caption = "" with get, set
