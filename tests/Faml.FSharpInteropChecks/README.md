# F# interoperability proof of concept

`dotnet run --project tests/Faml.FSharpInteropChecks/Faml.FSharpInteropChecks.fsproj -c Release`

This demonstrates an F# WPF class inheriting a view generated into a separate C# WPF project. It is not native F# code generation: the generated base and F# derived type are distinct, and named elements are obtained through the WPF name scope. Standard WPF binding and event behavior still applies. The window is not shown.
