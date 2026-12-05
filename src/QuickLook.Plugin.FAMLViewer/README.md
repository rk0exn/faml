# QuickLook.Plugin.FAMLViewer

[English](README.en.md) | 日本語

FAML (`.faml`) をスペース キーでプレビューする [QuickLook](https://github.com/QL-Win/QuickLook) のプラグインです。QuickLook 4.5.0 以降と .NET Framework 4.8 (Windows 10 May 2019 Update 以降に標準で搭載) が必要です。ビューアーの UI 自体も FAML (`ViewerPanel.faml`) で書いています。

| タブ | 内容 |
| --- | --- |
| プレビュー | 安全性を確認したうえで UI を表示します。`Window` はウィンドウの枠の中に、収まるように縮小して描画します。同じフォルダーに `App.faml` がある場合は、そのリソース (スタイル、ブラシ) を適用します。`Application` と `ResourceDictionary` は、リソースの一覧 (ブラシの見本、スタイルを適用したコントロールの例) で表示します。 |
| FAML | FAML 独自の構文 (`@xmlns`、`@!Binding(...)!`、`faml:` の指令) を区別した色分けで表示します。配色は Windows のアプリ モード (ライト／ダーク) に従います。 |
| XAML (変換後) | XAML 互換構文への変換結果です。Visual Studio 拡張機能と同じ規則で変換します。 |
| 情報 | ルート要素、`x:Class`、要素と Binding の数、`faml:Defer` / `faml:Async` の使用、プレビューで除外した項目の一覧を表示します。 |

## インストール

1. `QuickLook.Plugin.FAMLViewer.qlplugin` を、リリース フォルダーの `quicklook/` またはこのプロジェクトの `bin\Release\` から入手します。
2. エクスプローラーでファイルを選択し、スペース キーを押します。QuickLook がプラグインをインストールするかどうかを確認します。
3. QuickLook を再起動します。

アンインストールするには、`%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.FAMLViewer` を削除して QuickLook を再起動します。

## プレビューの安全性

QuickLook はダウンロードしたファイルを含め、あらゆるファイルをプレビューでき、プレビューは QuickLook のプロセス内で XAML を読み込みます。XAML をそのまま読み込むと、`ObjectDataProvider` による任意のメソッドの呼び出し、`x:Code`、`x:Static`、`clr-namespace` による任意のアセンブリのコードと型の使用、画像やフォントのソースと UNC パスによるネットワークや共有へのアクセス (資格情報が漏れるおそれがあります) が可能になります。`SafeXamlPreview` は、読み込む前に次のものを取り除きます。

| 除外するもの | 例 |
| --- | --- |
| 許可した WPF の表示用の型以外の型 | `ObjectDataProvider`、`XmlDataProvider`、`Window`、`Frame`、`WebBrowser`、`MediaElement`、`SoundPlayerAction`、`FrameworkElementFactory` (と `*.VisualTree`)、イベントで開始するアニメーション (`EventTrigger`、`BeginStoryboard`、`Storyboard`)、独自の (`clr-namespace` の) 型。表示用のコンテナー (パネル、デコレーター、コンテンツ コントロールと項目コントロール、テキスト) の中の独自の型は名前付きの枠で表示し、それ以外の場所では取り除きます。 |
| コードに関わる指令とイベント | `x:Class`、`x:Code`、`x:XData`、`x:Static`、`EventSetter`、イベント ハンドラーの属性 (`Click="..."`)。 |
| 場所の指定 | `Source`、`ImageSource`、`NavigateUri`、`FontUri`、`Icon`、URI・ファイル・UNC の値、フォント ファイルとカーソル ファイルの参照、色プロファイルの参照 (`ContextColor <URI> …`。色やブラシの値、Binding の `FallbackValue` を含む)。属性、プロパティ要素 (`<Image.Source>`)、テキスト内容 (`<FontFamily>\\server\share\#Font</FontFamily>`)、Setter の値 (Setter が指定するプロパティの型で判定) のいずれの書き方でも取り除きます。 |
| マークアップ拡張 | `Binding` (`Source` / `Converter` なし)、`TemplateBinding`、`StaticResource`、`DynamicResource`、`RelativeSource`、`x:Null`、`x:Type` (許可した WPF の型のみ。`TargetType` と `DataType` でも同様) 以外のすべて。プレフィックスに ASCII 以外の文字を使う書き方 (`{é:Static …}`) も同様に判定します。 |
| プレビューの外への参照 | `FindAncestor` / `AncestorType` を使う Binding、`Parent` を経由するパス、ドキュメントで定義していない名前の `ElementName`、安全なモードを持たない `<RelativeSource>` 要素。 |
| ポップアップ | `IsOpen`、`IsDropDownOpen`、`IsSubmenuOpen` (Setter を含む)。 |
| 名前空間 | WPF のプレゼンテーションと XAML の名前空間以外のすべて (`XamlReader` がアセンブリを読み込まないようにするため)。 |

Binding は DataContext なし (データなし) で表示します。プレビューは入力を受け付けない (ヒット テスト、フォーカス、キーボード ナビゲーションなし) ため、ツールヒント、メニュー、ポップアップが画面上に開くことはありません。256 段より深く入れ子になったドキュメントと 2 MB を超えるファイルはプレビューしません (それより大きいファイルは 8 MB までソースを表示します)。除外した内容は「情報」タブに、書かれたとおりの名前 (たとえば、プレビューがウィンドウの代わりに使う `Border` ではなく `Window` / `x:Class`) と FAML の行番号で一覧表示します。同じフォルダーの `App.faml` から除外したものには `App.faml:` を付けて表示します。

## 表示と FAML の意味

- **`@@`:** FAML コンパイラーと同じく `@` として表示します。これはプレビューと XAML タブに適用し、FAML タブはソースをそのまま表示します。
- **リテラル属性値の中の改行:** FAML と同じく改行として保持します。XAML タブでは `&#10;` と表示します。
- **スタイルの分離:** プレビューするコントロールには、ドキュメントのスタイル (`App.faml` からマージしたものを含む) または WPF の標準テーマを使います。QuickLook 自身の暗黙のスタイルは、ボタンなどのコントロールが表示されなくなるため遮断しています。

## 表示言語

プラグインの表示 (タブ名、情報、メッセージ) は日本語と英語に対応しています。既定は日本語で、Windows の UI の言語が英語の場合は英語になります。環境変数 `FAML_LANGUAGE=ja|en` で指定することもできます。

## ビルドとテスト

```powershell
dotnet build src/QuickLook.Plugin.FAMLViewer -c Release      # bin\Release\QuickLook.Plugin.FAMLViewer.qlplugin
dotnet build tests/QuickLook.FAMLViewerChecks -c Release
tests/QuickLook.FAMLViewerChecks/bin/Release/net48/QuickLook.FAMLViewerChecks.exe            # checks
tests/QuickLook.FAMLViewerChecks/bin/Release/net48/QuickLook.FAMLViewerChecks.exe show <file.faml> <out.png> dark 0
```

- **参照:** ビルドは、インストール済みの QuickLook の `QuickLook.Common.dll` (`%LOCALAPPDATA%\Programs\QuickLook` または `%ProgramFiles%\QuickLook`。`-p:QuickLookDir=` で変更できます) を参照します。パッケージには含めません。
- **検証:** テストは QuickLook を起動せず、QuickLook の `IViewer` API を通じてプラグインを呼び出します。次を確認します。
  - ファイルの扱い。
  - リポジトリのすべての `.faml` ファイルのプレビュー。
  - 悪意のあるドキュメントがコードを実行しないこと (`ObjectDataProvider` によるファイルの書き込みが起きないことの確認を含む)、および上記の項目が、プロパティ要素、テキスト内容、Setter の値として書かれた場合も含めて取り除かれること。
  - 深さの制限、除外の一覧の FAML の行番号、読み取れないファイル、不正な FAML。

## ライセンス

このプラグインは、FAML のほかの部分と同じく MIT ライセンスで公開しています ([LICENSE](../../LICENSE)。`.qlplugin` にも同梱)。QuickLook と `QuickLook.Common` は GPL-3.0 で配布されています。このプラグインはインストール済みの QuickLook の `QuickLook.Common` を参照し、同梱しません。MIT ライセンスは GPL-3.0 と両立します (QuickLook のプラグインは一般に GPL-3.0 または互換のライセンスで公開されています)。
