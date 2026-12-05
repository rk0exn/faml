# QuickLook.Plugin.FAMLViewer

English | [日本語](README.md)

A [QuickLook](https://github.com/QL-Win/QuickLook) plugin that previews FAML (`.faml`) files with the space bar. It requires QuickLook 4.5.0 or later and .NET Framework 4.8, which ships with Windows 10 May 2019 Update and later. The viewer UI itself is written in FAML (`ViewerPanel.faml`).

| Tab | Contents |
| --- | --- |
| Preview | Renders the UI after a safety check. A `Window` is drawn inside a window frame, scaled down to fit. If an `App.faml` sits in the same folder, its resources (styles, brushes) are applied. An `Application` or `ResourceDictionary` is shown as a gallery of its resources (brush swatches, styled sample controls). |
| FAML | Syntax highlighting with FAML's own constructs (`@xmlns`, `@!Binding(...)!`, `faml:` directives) colored separately. Theme follows the Windows app mode (light / dark). |
| XAML (converted) | The XAML-compatible conversion, using the same rules as the Visual Studio extension. |
| Info | Root element, `x:Class`, element and binding counts, use of `faml:Defer` / `faml:Async`, and the list of items the preview removed. |

## Installation

1. Get `QuickLook.Plugin.FAMLViewer.qlplugin`, from the release folder's `quicklook/` or this project's `bin\Release\`.
2. Select the file in Explorer and press the space bar. QuickLook asks whether to install the plugin.
3. Restart QuickLook.

To uninstall, delete `%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.FAMLViewer` and restart QuickLook.

## Preview safety

QuickLook can preview any file, including downloads, and the preview loads XAML inside the QuickLook process. Loading XAML as is allows arbitrary method calls through `ObjectDataProvider`, code and types from any assembly through `x:Code`, `x:Static` and `clr-namespace`, and network or share access through image and font sources and UNC paths (which can leak credentials). Before loading, `SafeXamlPreview` removes:

| Removed | Examples |
| --- | --- |
| Types other than the allowed WPF visual types | `ObjectDataProvider`, `XmlDataProvider`, `Window`, `Frame`, `WebBrowser`, `MediaElement`, `SoundPlayerAction`, `FrameworkElementFactory` (and `*.VisualTree`), event-started animations (`EventTrigger`, `BeginStoryboard`, `Storyboard`), custom (`clr-namespace`) types. Custom types in visual containers (panels, decorators, content and items controls, text) are shown as labelled frames; elsewhere they are removed. |
| Code-related directives and events | `x:Class`, `x:Code`, `x:XData`, `x:Static`, `EventSetter`, event handler attributes (`Click="..."`). |
| Locations | `Source`, `ImageSource`, `NavigateUri`, `FontUri`, `Icon`, URI, file or UNC values, font-file and cursor-file references, color-profile references (`ContextColor <URI> …` in colors, brushes and binding `FallbackValue`s), in every syntax: attributes, property elements (`<Image.Source>`), text content (`<FontFamily>\\server\share\#Font</FontFamily>`) and setter values (checked against the type of the property the setter names). |
| Markup extensions | Everything except `Binding` (without `Source` / `Converter`), `TemplateBinding`, `StaticResource`, `DynamicResource`, `RelativeSource`, `x:Null` and `x:Type` (allowed WPF types only, also in `TargetType` and `DataType`), whatever characters the prefix uses (`{é:Static …}`). |
| References outside the preview | Bindings with `FindAncestor` / `AncestorType`, paths through `Parent`, `ElementName` of a name the document does not define, `<RelativeSource>` elements without a safe mode. |
| Popups | `IsOpen`, `IsDropDownOpen`, `IsSubmenuOpen` (also as setters). |
| Namespaces | Everything other than the WPF presentation and XAML namespaces, so `XamlReader` loads no assembly. |

Bindings are displayed without a DataContext (no data), and the preview takes no input (no hit testing, focus or keyboard navigation), so no tooltip, menu or popup opens over the screen. Documents nested more than 256 levels deep and files larger than 2 MB are not previewed (larger files show their source, up to 8 MB). What was removed is listed in the Info tab, under the names as written (for example `Window` / `x:Class`, not the `Border` the preview uses in place of a window) and at their FAML line; removals from a sibling `App.faml` are listed with an `App.faml:` prefix.

## Display and FAML semantics

- **`@@`:** shown as `@`, as the FAML compiler decodes it. This applies to the preview and the XAML tab; the FAML tab shows the source as is.
- **Line breaks inside a literal attribute value:** kept as line breaks, as in FAML. The XAML tab shows them as `&#10;`.
- **Style isolation:** the previewed controls use the document's styles (including those merged from `App.faml`) or the standard WPF theme. QuickLook's own implicit styles are blocked, because they made controls such as buttons disappear.

## Display language

The plugin's text (tab names, information and messages) is available in Japanese and English. Japanese is the default; English is used when the Windows UI language is English. The environment variable `FAML_LANGUAGE=ja|en` can also choose it.

## Build and tests

```powershell
dotnet build src/QuickLook.Plugin.FAMLViewer -c Release      # bin\Release\QuickLook.Plugin.FAMLViewer.qlplugin
dotnet build tests/QuickLook.FAMLViewerChecks -c Release
tests/QuickLook.FAMLViewerChecks/bin/Release/net48/QuickLook.FAMLViewerChecks.exe            # checks
tests/QuickLook.FAMLViewerChecks/bin/Release/net48/QuickLook.FAMLViewerChecks.exe show <file.faml> <out.png> dark 0
```

- **Reference:** the build references `QuickLook.Common.dll` of an installed QuickLook (`%LOCALAPPDATA%\Programs\QuickLook` or `%ProgramFiles%\QuickLook`; override with `-p:QuickLookDir=`). It is not included in the package.
- **Checks:** the tests call the plugin through QuickLook's `IViewer` API without starting QuickLook. They check:
  - file handling;
  - previews of every `.faml` file in the repository;
  - that a hostile document runs no code (including a check that a file write by `ObjectDataProvider` does not happen) and that the items listed above are removed, also when written as property elements, text content or setter values;
  - depth limits, FAML line numbers in the removal list, unreadable files and malformed FAML.

## License

The plugin is published under the MIT License, like the rest of FAML ([LICENSE](../../LICENSE); the `.qlplugin` carries it). QuickLook and `QuickLook.Common` are distributed under GPL-3.0; the plugin references `QuickLook.Common` of the installed QuickLook and does not bundle it. The MIT License is compatible with GPL-3.0, which QuickLook plugins are generally published under or compatible with.
