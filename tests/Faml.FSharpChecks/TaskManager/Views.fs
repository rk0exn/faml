namespace TaskManager

/// The TaskManager sample's markup compiled to F# (a check of the translation of a large application's markup:
/// faml:Async resources, templates, triggers, faml:Defer, controls of a C# library). The code-behind only implements
/// the handlers the markup names.
type MainWindow() =
    inherit MainWindowBase()
    override _.OnMinimizeClick(_, _) = ()
    override _.OnMaximizeClick(_, _) = ()
    override _.OnCloseClick(_, _) = ()
    override _.OnProcessSorting(_, _) = ()

type MessageDialog() =
    inherit MessageDialogBase()
    override _.OnCloseClick(_, _) = ()
    override _.OnPrimaryClick(_, _) = ()
