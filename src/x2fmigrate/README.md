# x2fmigrate

[English](README.en.md) | 日本語

`x2fmigrate` は次の手順で既存のプロジェクトを FAML に移行します。

1. プロジェクトを**新しい**ディレクトリに複製します。
2. 評価済みの WPF XAML 項目を FAML に変換し、ビルド統合を追加します。
3. 複製をビルドし、成功した場合にだけ結果を公開します。

移行元のディレクトリは意図的に変更しません。既存の出力先も上書きしません。プロジェクトのビルドでは MSBuild のターゲットとパッケージの復元が実行されるため、信頼できるプロジェクトにのみ使用してください。

```powershell
dotnet build src/x2fmigrate/x2fmigrate.csproj -c Release
src/x2fmigrate/bin/Release/net10.0/x2fmigrate.exe C:/path/App.csproj --output C:/path/App-faml
```

`--faml-dotnet 10` または `11` で、移行後のプロジェクトが使う FAML のツールの .NET (`FamlToolDotNetVersion`) を指定できます。`Auto` (既定) ではビルドする SDK に合わせて選択します。

ビルド時の XAML の自動アップグレード (`WPFExtension.FAMLFramework` を参照した通常の WPF プロジェクト) も、x2fmigrate の変換を使います。パッケージの `tools/net10.0` と `tools/net11.0` (.NET 版) または `tools/net48` (.NET Framework 4.8 版。.NET SDK のないビルド) にある x2fmigrate を、ビルドが `x2fmigrate --build <request.txt>` として実行します。このモードは移行とは異なり、プロジェクトを変更せず、`obj\…\faml\xaml\` に FAML と生成 C# を作ります。

旧形式の .NET Framework 4.8 または 4.8.1 WPF プロジェクトでは、必要に応じて既存の構成とプラットフォームを指定します。

```powershell
x2fmigrate.exe C:/path/NxConsole.csproj --output C:/path/NxConsole-faml --configuration Debug_N481 --platform x64
```

## 表示言語

メッセージは日本語と英語で表示します。既定は日本語で、コンソールの UI の言語が英語の場合は英語になります。`--language ja|en` (または環境変数 `FAML_LANGUAGE=ja|en`) で指定できます。ビルド時の自動アップグレードでは、MSBuild のプロパティ `FamlLanguage` に従います。

自動アップグレードのレポート (`obj\…\faml\xaml\report.txt`) の行頭 (`FAML  ` / `XAML  `) はどの言語でも同じで、理由だけを翻訳します。

## 要件と制約

- 旧形式のプロジェクトには Visual Studio の MSBuild と、対象バージョンの .NET Framework 参照アセンブリが必要です。MSBuild が見つからない場合は、`--msbuild <MSBuild.exe のパス>` を指定してください。
- 現在の実装は、`--framework-project <WPFExtension.FAMLFramework.csproj のパス>` で指定したプロジェクトを使用するか、ソースツリーから検出します。移行後のプロジェクト ファイルはこのソースツリーを絶対パスで参照するため、ソースツリーを移動または削除した場合はパスの更新が必要です。
- SDK 形式の C# WPF プロジェクトは `net11.0-windows`、`net10.0-windows`、`net48`、`net481`、旧形式は .NET Framework 4.8 または 4.8.1 が対象です。ターゲット フレームワークを更新することはありません。
- F#、マルチターゲット、条件付きの Page／ApplicationDefinition 項目、プロジェクト外の XAML、WPF 以外のプラットフォームは、移行方法を実装するまでエラーとして拒否します。

複製のビルドが成功しても、UI が同じように動作することの証明にはなりません。移行後のアプリで、カスタム コントロール、スタイル、リソース、Binding、起動、イベントを確認してください。未対応の FAML 構文がある場合、複製のビルドが失敗し、結果は公開されません。検証は、指定したビルド構成でのみ行います。

`pwsh -NoProfile -File tests/x2fmigrate/check.ps1` は移行と拒否の検証を実行し、確認用に一時出力ディレクトリを表示します。
