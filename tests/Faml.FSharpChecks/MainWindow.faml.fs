namespace Faml.FSharpChecks

open System.Windows

/// The code-behind: derives from the generated MainWindowBase and implements the handlers named in the markup.
type MainWindow() =
    inherit MainWindowBase()
    member val Clicks = 0 with get, set
    member val Entered = 0 with get, set
    member val LoadedCount = 0 with get, set
    override this.OnClick(_sender, _e) = this.Clicks <- this.Clicks + 1
    override this.OnEnter(_sender, _e) = this.Entered <- this.Entered + 1
    override this.OnLoaded(_sender, _e) = this.LoadedCount <- this.LoadedCount + 1
