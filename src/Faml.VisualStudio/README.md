# FAML Tools for Visual Studio 2026

[English](README.en.md) | 日本語

`Faml.VisualStudio` は、WPF の `.faml` を FAML 構文のまま編集し、Visual Studio の XAML デザイナーでプレビューするための Visual Studio 2026 (18.x) 拡張機能です。

- **FAML エディター**: `.faml` は FAML コンテンツ タイプのテキスト エディターで開きます。`@xmlns "..."`、`!(this.namespace)`、`@!Binding(...)!`、`@@` などの FAML 構文を、エラーとして扱わずに色分けします。FAML 構文の誤りと XML の誤りは、FAML 上の位置に波線で表示します。
- **入力中の検証**: 存在しない型 (`<Gird>`)、プロパティ・イベント (`Colour="Red"`)、添付プロパティ (`Grid.Rows`)、プロパティ要素 (`<ResourceDictionary.MergedDictionary>`) を、入力が止まってから約 0.3 秒後に波線で表示します (バックグラウンドで判定)。型情報はプロジェクトの参照アセンブリ (ビルドが書き出す `obj\...\faml\references.txt`) から MetadataLoadContext で読むため、プロジェクトの WPF のバージョンとコントロール ライブラリ (ModernWpf など) に一致します。ビルド前はインストール済みの .NET WindowsDesktop ランタイムを使います。プロジェクト自身の型 (アセンブリ指定のない `clr-namespace`)、解決できない XML 名前空間、`mc:Ignorable` の内容は検証せず、ビルド (FAML001) に任せます。
- **入力支援**: XML エディターと同じく、開始タグの `>` を入力すると終了タグ (`</ResourceDictionary>`) を自動で挿入し、カーソルはタグの間に置きます。開始タグと終了タグの間で Enter を押すと、終了タグを次の行に移し、カーソルを 1 段深い行に置きます。改行時は自動でインデントします (要素の内側は 1 段深く、終了タグは開始タグの位置に、複数行の開始タグは最初の属性の位置に揃えます)。インデント幅とタブ／スペースはエディターの設定に従います。
- **プレビュー**: FAML を内部で XAML に変換し、`obj\faml\preview\<パス>.xaml` に出力して、Visual Studio の XAML デザイナー (`.xaml` と同じデザイナー) で表示します。`.faml` を開くと右側のタブ グループに自動で開き、編集から約 0.4 秒後に反映します。プレビューはデザイン画面だけを表示し、デザイナーの XAML ペイン (生成した XAML) はデザイナー自身の「ウィンドウを折りたたむ」機能で折りたたみます。コードは左側の FAML エディターで編集します。この折りたたみはプレビューだけに適用し、通常の `.xaml` のレイアウト設定は変更しません。ソリューションを開き直したときに通常のエディターで復元されたプレビューのタブは、デザイナーで開き直します。
- **双方向の同期**: デザイン画面は自動生成した XAML を表示し、コードは FAML エディターで扱います。デザイナーでの変更 (生成 XAML の変更) は、XAML の差分を位置対応表で FAML に写して `.faml` に適用します。`{Binding ...}` の変更は、可能な場合 `@!Binding(...)!` の形で書き戻し、`@xmlns` などの FAML 構文は維持します。差分は行単位 (改行コードを無視した LCS) で求め、変更された行だけを最小の範囲で書き換えます。デザイナーによる改行コードの正規化は変更として扱いません。複数の FAML 独自構文を含む文書の大半を書き換える変更 (整形など) と、変換し直してもデザイナーの XAML に一致しない結果は適用せず、FAML から生成し直します (FAML が常に正です)。差分の写像は `tests/Faml.XamlSyntaxChecks` で、実際の書き戻しは実験用インスタンスで検証しています (生成 XAML の文書を自動化 API で編集して確認。マウスによるデザイン画面の操作は自動テストしていません)。
- **IntelliSense**: 内蔵の補完を表示します (VS 2026 の XAML 言語サービスは、拡張機能が開いたプレビューに対して補完を返さないため)。入力中の検証と同じ型情報 (プロジェクトの参照アセンブリ) から、次の候補を提示します。
  - `<` の後: 要素名 (宣言済みのプレフィックス付きの型を含む) と、親要素のプロパティ要素 (`<ResourceDictionary>` の中では `ResourceDictionary.MergedDictionaries` など)。`<Grid.` のようにドットまで入力すると、その型のプロパティ要素。
  - `</` の後: 閉じていない最も内側の要素 (確定すると `>` まで入力されます)。
  - 開始タグの中: プロパティ、イベント、添付プロパティ (`Grid.Row` など)、`x:Name` などのディレクティブ。
  - FAML 独自構文とコメントの内部では、補完を表示しません。
- **コマンド**: エディターとソリューション エクスプローラーのコンテキスト メニューに、「Show FAML Preview」と「Convert to XAML-compatible syntax」を追加します。
- **プロジェクト テンプレート**: 「FAML WPF Application」(SDK 形式。作成時のダイアログで .NET 10 / .NET 11 を選択し、インストール済みの最新の SDK を既定で選択)。FAML 構文で作成されます。選択した .NET をターゲット フレームワークと `FamlToolDotNetVersion` (FAML のツールの .NET) に設定します。
- **表示言語**: メニュー、ダイアログ、診断などのメッセージを日本語と英語で表示します。既定は日本語で、Visual Studio の UI の言語が英語の場合は英語になります。環境変数 `FAML_LANGUAGE=ja|en` で指定することもできます (リポジトリの README の「表示言語」を参照)。
- **通常の WPF プロジェクト**: `WPFExtension.FAMLFramework` を参照した通常の WPF プロジェクトの `.xaml` は、Visual Studio では通常どおり XAML エディターとデザイナーで編集します。ビルド時に FAML に変換してコンパイルします (リポジトリの README の「既存の WPF アプリ」を参照)。

## 仕組み

- **変換と位置対応表**: `FamlXamlSyntax.Convert` は、FAML から XAML への変換結果と、書き換えた範囲の一覧を返します。書き換えていない文字は両方のテキストで同一で、`ToXaml`／`ToFaml` で相互に位置を変換できます。`tests/Faml.XamlSyntaxChecks` は、リポジトリとテンプレートのすべての `.faml` について、変換後の生成コードが同一であることと、全文字の位置の往復対応を検証します。
- **プロジェクト システム**: FAML のビルド パッケージは、プロジェクト システム用のスキーマ (`Faml.ProjectItemsSchema.xaml`、`Faml.xaml`) を追加します。`.faml` は `Faml` 項目として扱われます。プレビュー ファイルは `FamlPreview` 項目 (非表示、コンパイル対象外) としてプロジェクトに含まれ、XAML デザイナーにプロジェクトのコンテキストが渡ります。SDK 形式のプロジェクトではワイルドカードで自動的に含まれます。ワイルドカードを再評価しない従来のプロジェクト システム (SDK 形式でない .NET Framework プロジェクト) では、初回のプレビュー時に拡張機能が `FamlPreview` 項目をプロジェクト ファイルに追加します。
- **テンプレートとパッケージ**: テンプレートのウィザード (`FamlTemplateWizard`) は、VSIX に同梱した FAML の NuGet パッケージを `%LOCALAPPDATA%\Faml\packages` にコピーします。作成したプロジェクトは、`RestoreAdditionalProjectSources` でそこから復元します。
- **ビルド**: Visual Studio 内のビルドでは生成ファイル方式を使用します。ビルド時のコンパイラーは `FamlToolDotNetVersion` で選択します。`10` / `11` はその .NET の SDK が必要です。`Framework` (.NET SDK がない場合の `Auto` の選択) は .NET Framework 4.8 版のツールを使い、SDK は不要です。

## ビルドとインストール

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" src/Faml.VisualStudio/Faml.VisualStudio.csproj -restore -p:Configuration=Release
# 実験用インスタンスにのみインストールする場合 (インストール後に構成を更新します):
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe" /rootSuffix:Exp src/Faml.VisualStudio/bin/Release/net472/Faml.VisualStudio.vsix
& "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\devenv.exe" /rootsuffix Exp /updateconfiguration
```

テンプレートのウィザード アセンブリには厳密名を付けています (`Faml.VisualStudio.snk`、`PublicKeyToken=453115a67706780b`)。アセンブリの ID が変わると、ビルドがエラーになります。

## 制約

- プレビューと IntelliSense は、プロジェクトに属する `.faml` が対象です。プロジェクト外のファイルでは、FAML の色分けと診断だけが動作します。
- プレビューは `obj\faml\preview` (既定の `BaseIntermediateOutputPath`) に出力されます。
- 入力中の検証と補完は、参照アセンブリの型が対象です。プロジェクト自身の型は提示・検証せず、ビルド時の FAML コンパイラー (FAML001) が検証します。
- 従来のプロジェクト システムでは、追加した `FamlPreview` 項目 (`obj\faml\preview\*.xaml`) がソリューション エクスプローラーに表示されます。コンパイル対象外のため、ビルドには影響しません。
- F# (`wpf-fsharp`) は、この拡張機能の対象外です。
