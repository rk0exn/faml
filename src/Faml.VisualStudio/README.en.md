# FAML Tools for Visual Studio 2026

English | [日本語](README.md)

`Faml.VisualStudio` is a Visual Studio 2026 (18.x) extension for editing WPF `.faml` files in FAML syntax and previewing them in Visual Studio's XAML designer.

- **FAML editor**: `.faml` files open in a text editor with the FAML content type. FAML constructs such as `@xmlns "..."`, `!(this.namespace)`, `@!Binding(...)!` and `@@` are highlighted without being treated as errors. FAML syntax errors and XML errors are underlined with squiggles at their location in the FAML.
- **Validation as you type**: types that do not exist (`<Gird>`), properties and events (`Colour="Red"`), attached properties (`Grid.Rows`) and property elements (`<ResourceDictionary.MergedDictionary>`) are underlined about 0.3 seconds after typing stops (checked in the background). Type information is read with MetadataLoadContext from the project's reference assemblies (`obj\...\faml\references.txt`, written by the build), so it matches the project's WPF version and control libraries (such as ModernWpf). Before the first build, the installed .NET WindowsDesktop runtime is used. The project's own types (`clr-namespace` without an assembly), XML namespaces that cannot be resolved and the content of `mc:Ignorable` are not validated and are left to the build (FAML001).
- **Typing assistance**: as in the XML editor, typing `>` in a start tag inserts the end tag (`</ResourceDictionary>`) and places the caret between the tags. Pressing Enter between a start tag and its end tag moves the end tag to the next line and places the caret on a line indented one level deeper. New lines are indented automatically (one level deeper inside an element, end tags aligned with their start tag, multi-line start tags aligned with the first attribute). Indent size and tabs/spaces follow the editor settings.
- **Preview**: converts FAML to XAML internally, writes it to `obj\faml\preview\<path>.xaml` and shows it in Visual Studio's XAML designer (the same designer as for `.xaml`). Opening a `.faml` opens the preview automatically in the tab group on the right, and edits are reflected about 0.4 seconds later. The preview shows only the design surface: the designer's XAML pane (the generated XAML) is collapsed with the designer's own "Collapse pane" feature. Code is edited in the FAML editor on the left. The collapse applies only to the preview and does not change the layout settings of regular `.xaml` files. Preview tabs that were restored in the regular editor when a solution was reopened are reopened in the designer.
- **Two-way synchronization**: the design surface shows the generated XAML, and code is handled in the FAML editor. Changes made in the designer (changes to the generated XAML) are mapped to the FAML through the position map and applied to the `.faml`. Changes to `{Binding ...}` are written back as `@!Binding(...)!` where possible, and FAML constructs such as `@xmlns` are preserved. The diff is computed per line (an LCS that ignores line endings), and only the changed lines are rewritten, over the smallest range. Line-ending normalization by the designer is not treated as a change. Changes that rewrite most of a document containing several FAML-specific constructs (such as reformatting), and results that do not match the designer's XAML when converted again, are not applied; the XAML is regenerated from the FAML instead (the FAML is always authoritative). The diff mapping is verified in `tests/Faml.XamlSyntaxChecks`, and the actual write-back in the experimental instance (by editing the generated XAML document through the automation API; mouse operations on the design surface are not tested automatically).
- **IntelliSense**: shows built-in completion (VS 2026's XAML language service returns no completion for previews opened by an extension). From the same type information as the validation (the project's reference assemblies), it offers:
  - After `<`: element names (including types with declared prefixes) and property elements of the parent element (such as `ResourceDictionary.MergedDictionaries` inside `<ResourceDictionary>`). After typing up to the dot, as in `<Grid.`, the property elements of that type.
  - After `</`: the innermost unclosed element (committing it also types the `>`).
  - Inside a start tag: properties, events, attached properties (such as `Grid.Row`) and directives such as `x:Name`.
  - No completion is shown inside FAML-specific constructs or comments.
- **Commands**: adds "Show FAML Preview" and "Convert to XAML-compatible syntax" to the context menus of the editor and Solution Explorer.
- **Project template**: "FAML WPF Application" (SDK-style; choose .NET 10 / .NET 11 in a dialog when creating it, with the latest installed SDK selected by default). It is created in FAML syntax. The chosen .NET is set as the target framework and as `FamlToolDotNetVersion` (the .NET of the FAML tools).
- **Display language**: messages such as menus, dialogs and diagnostics are available in Japanese and English. Japanese is the default; English is used when Visual Studio's UI language is English. The environment variable `FAML_LANGUAGE=ja|en` can also choose it (see "Display language" in the repository README).
- **Regular WPF projects**: the `.xaml` files of a regular WPF project that references `WPFExtension.FAMLFramework` are edited in Visual Studio's XAML editor and designer as usual. They are converted to FAML and compiled at build time (see "Existing WPF apps" in the repository README).

## How it works

- **Conversion and position map**: `FamlXamlSyntax.Convert` returns the result of converting FAML to XAML, together with the list of rewritten ranges. Characters that were not rewritten are identical in both texts, and `ToXaml`/`ToFaml` convert positions in either direction. `tests/Faml.XamlSyntaxChecks` verifies, for every `.faml` in the repository and the templates, that the generated code after conversion is identical and that every character position round-trips.
- **Project system**: the FAML build package adds schemas for the project system (`Faml.ProjectItemsSchema.xaml`, `Faml.xaml`). `.faml` files are treated as `Faml` items. Preview files are included in the project as `FamlPreview` items (hidden, not compiled), so the XAML designer receives the project context. In SDK-style projects they are included automatically by a wildcard. In the legacy project system, which does not re-evaluate wildcards (non-SDK-style .NET Framework projects), the extension adds the `FamlPreview` item to the project file on the first preview.
- **Template and package**: the template wizard (`FamlTemplateWizard`) copies the FAML NuGet package bundled in the VSIX to `%LOCALAPPDATA%\Faml\packages`. Created projects restore it from there through `RestoreAdditionalProjectSources`.
- **Build**: builds inside Visual Studio use generated files. The compiler used at build time is chosen with `FamlToolDotNetVersion`. `10` / `11` require the SDK of that .NET. `Framework` (what `Auto` chooses without a .NET SDK) uses the .NET Framework 4.8 tools and needs no SDK.

## Build and install

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" src/Faml.VisualStudio/Faml.VisualStudio.csproj -restore -p:Configuration=Release
# To install into the experimental instance only (then update its configuration):
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp src/Faml.VisualStudio/bin/Release/net472/Faml.VisualStudio.vsix
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\devenv.exe" /rootsuffix Exp /updateconfiguration
```

The template wizard assembly is strong-named (`Faml.VisualStudio.snk`, `PublicKeyToken=453115a67706780b`). If the assembly identity changes, the build fails with an error.

## Limitations

- The preview and IntelliSense apply to `.faml` files that belong to a project. For files outside a project, only FAML highlighting and diagnostics work.
- The preview is written to `obj\faml\preview` (the default `BaseIntermediateOutputPath`).
- Validation and completion as you type cover the types of the reference assemblies. The project's own types are neither offered nor validated; the FAML compiler checks them at build time (FAML001).
- In the legacy project system, the added `FamlPreview` items (`obj\faml\preview\*.xaml`) appear in Solution Explorer. They are not compiled, so they do not affect the build.
- F# (`wpf-fsharp`) is not supported by this extension.
