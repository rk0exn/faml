# FAML

[English](README.en.md) | 日本語

FAML は WPF 専用の、XML 系マークアップから UI ツリーをビルド時に生成する試作です。対応範囲では `.faml` を C# または F# に変換し、実行時の FAML／XAML パースを行わず、WPF の API でオブジェクトを作成します。WPF の Binding などフレームワーク自身の実行時処理は残ります。

**WPF の XAML の機能を完全に実装したものではありません。** 未対応の構文やプロジェクトはエラーになります。既存アプリの移行に使用する前に、そのアプリのビルドと動作の検証が必要です。

## v1.6.0 (最新の安定版: [v1.6.0](https://github.com/rk0exn/faml/releases/tag/v1.6.0))

v1.6.0 の正式版です。機能は v1.6.0-beta.1 と同じで、依存関係のセキュリティ更新を含みます。`main` ブランチは安定版のリリースだけを含み、プレリリースは `dev` ブランチで開発して GitHub の Releases でプレリリースとして配布します。

- **セキュリティ更新 (v1.6.0):** ツールが使う .NET のライブラリー (`System.Text.Json`、`System.Reflection.MetadataLoadContext` など) を 10.0.15 から 10.0.16 に更新しました。v1.6.0-beta.1 の公開後に発表された .NET のサービス拒否の脆弱性 ([CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)、[CVE-2026-136570](https://github.com/advisories/GHSA-mr7c-36pq-2g89)。いずれも深刻度は高) の修正で、.NET Framework 4.8 版のツール (`x2fmigrate.exe`、`x2cc.exe`) が同梱する `System.Text.Json` が対象でした。.NET 10 / 11 版のツールはインストールされている .NET ランタイムのライブラリーを使うため、.NET 10.0.16 / 11.0.1 以降への更新を推奨します。
- **F# の完全対応 (v1.6.0-beta.1):** F# プロジェクトの `.faml` を、C# と同じ FAML のすべての機能 (リソース、スタイル、トリガー、テンプレート、Binding、イベント、`x:Name`、添付プロパティ、テキストとインラインの内容、`faml:Defer`、`faml:Async`、プロジェクト自身の型) で F# にコンパイルします。F# プロジェクトでは `FamlBackend=wpf-fsharp` が既定です。F# のコードビハインドは、生成される基底クラス (`MainWindowBase`) から派生し、マークアップのイベント ハンドラーを `override` で実装します ([詳細](#f-への対応))。試作の F# ビルダー (`MainWindowFaml.initialize`) は廃止しました。
- **X2CC (XAML to C# Converter) (v1.6.0-beta.1):** WPF の XAML を、同じオブジェクト ツリーを WPF の API で構築する C# の partial クラスに変換する新しいツールです。出力は WPF だけに依存し (FAML のライブラリーは不要)、ファイル単位とプロジェクト単位で変換できます ([詳細](#x2ccxaml-to-c-converter))。`.faml` と FAML のコンパイラーは引き続き拡張しますが、将来は XAML から C# への直接の変換 (X2CC) に移行する予定です。
- **生成ファイルの場所 (v1.6.0-beta.1):** 生成ファイル方式の出力先 (`obj/.../faml/<backend>/`) を、プロジェクト内のフォルダー (リンクされたファイルは `Link`) ごとに分けました。異なるフォルダーにある同じ名前の `.faml` が同じ出力を共有することはありません。

## v1.5.0

- **正式リリースと MIT ライセンス (v1.5.0):** v1.5.0 の正式版です。機能は v1.5.0-rc.2.1 と同じです。MIT ライセンスで公開し、配布物に `LICENSE` と、同梱するサードパーティのコンポーネントの通知 (`THIRD-PARTY-NOTICES.md`) を含めました ([ライセンス](#ライセンス))。
- **作成者 (v1.5.0-rc.2.1):** NuGet パッケージの作成者 (`authors`)、アセンブリの会社名と著作権、VSIX の発行者を `rk0exn` にしました。機能は v1.5.0-rc.2 と同じです。
- **脆弱性の修正 (v1.5.0-rc.2):** QuickLook プラグインのプレビューの安全性の確認に 2 件の欠陥があり、細工した `.faml` をプレビューするだけで外部への接続が起きる場合がありました。色の値 `ContextColor <URI> …` (色プロファイルの読み込み。UNC パスでは Windows の資格情報が送られる) と、ASCII 以外の文字のプレフィックスで書いたマークアップ拡張 (`{é:Static …}` など、許可していない拡張の実行) を取り除くようにしました。QuickLook プラグインを使用している場合は更新してください ([詳細](src/QuickLook.Plugin.FAMLViewer/README.md#プレビューの安全性))。
- **リリース候補 (v1.5.0-rc.1):** 機能は v1.5.0-beta.3 と同じです。検証はリポジトリ内の入力だけで行い、GitHub Actions で `tests/run-all.ps1` の全 14 項目を実行します ([検証](#検証))。
- **日本語と英語 (v1.5.0-beta.3):** コンパイラー、ソースジェネレーター、x2fmigrate、ビルド、Visual Studio 拡張機能、QuickLook プラグインのメッセージを日本語と英語で表示します。既定は日本語で、UI の言語が英語の場合は英語になります ([詳細](#表示言語))。README も日本語版と英語版を用意しました。
- **アイコン (v1.5.0-beta.3):** VSIX と NuGet パッケージに、新しいシンプルなアイコンを付けました。
- **修正 (v1.5.0-beta.3):** .NET Framework 4.8 版の単体のコンパイラー (`--references` を指定しない `Faml.Compiler.exe`) が「Metadata image doesn't represent an assembly」で失敗していました。フレームワークのディレクトリにあるアセンブリでない DLL は読み飛ばすようにしました。
- **既存の WPF アプリをそのまま FAML に:** `WPFExtension.FAMLFramework` を参照するだけで、通常の WPF プロジェクトの XAML をビルド時に x2fmigrate が FAML に変換してコンパイルします。`.xaml` もコードビハインドも、Visual Studio での編集も通常の WPF のままです。TaskManager の XAML 版では、参照を加えるだけで .NET 11 での起動 (最初のフレームまで) が 13% 速くなり、手で FAML に書き直した版と同じになりました ([詳細](#既存の-wpf-アプリxaml-の自動アップグレード)、[測定](docs/RESULTS.md))。
- **版の区分を撤去:** N10 / N11 / NGlobal の区別をなくし、1 つのパッケージ (`WPFExtension.FAMLFramework`) と 1 つの拡張機能で .NET 10 / .NET 11 と .NET Framework 4.8 / 4.8.1 の WPF に対応します ([詳細](#faml-のツールの-net-と配布物))。
- **.NET Framework 版のツールを同梱:** コンパイラーと x2fmigrate の .NET Framework 4.8 版をパッケージに含めました。.NET 10 / 11 SDK のない環境 (旧形式の .NET Framework プロジェクトを Visual Studio の MSBuild でビルドする場合など) でも、FAML のコンパイルと XAML の自動アップグレードが動作します。ツールは `FamlToolDotNetVersion` (`10` / `11` / `Framework` / `Auto`) で選択します。
- **コンパイラー:** 要素のテキスト内容 (`<TextBlock>こんにちは</TextBlock>`、`<Button>OK</Button>`、インライン要素との混在)、`x:ClassModifier`、`x:FieldModifier` に対応しました。

## 既存の WPF アプリ (XAML の自動アップグレード)

通常の WPF プロジェクト (C#、SDK 形式または旧形式の `PackageReference`。.NET 10 / 11、.NET Framework 4.8 / 4.8.1) に `WPFExtension.FAMLFramework` を追加すると (推移的な参照を含む)、ビルドのたびに次のように動作します。

1. x2fmigrate がプロジェクトの XAML (`Page`、`ApplicationDefinition`) を `obj\…\faml\xaml\` に FAML として変換し、同じプロセスで FAML コンパイラーがコンパイルします。変更のあったファイルだけを処理し、何も変わっていなければ実行しません。
2. 変換したファイルは WPF のマークアップ コンパイル (BAML) から外れ、生成した C# がコンパイルされます。実行時の XAML の解析はなくなります。
3. 安全に変換できないファイルは、通常の XAML のままコンパイルします。

```xml
<ItemGroup>
  <PackageReference Include="WPFExtension.FAMLFramework" Version="1.6.0" />
</ItemGroup>
```

- **編集は通常の WPF と同じ:** プロジェクトの `.xaml`、コードビハインド (`InitializeComponent`、`x:Name` のフィールド、イベント ハンドラー) はそのまま使います。Visual Studio の XAML エディター、デザイナー、IntelliSense はデザイン時ビルドを使うため、変換の影響を受けません。
- **XAML のまま残すファイル:** 次のファイルは BAML のままです。判定結果は `obj\…\faml\xaml\report.txt` に記録し、構文の理由で残したファイルはビルドの出力にも表示します。
  - `x:Class` がないもの、ルートが `ResourceDictionary` のもの (`Source` や `LoadComponent` で URI から読み込まれるため)。
  - ほかの XAML や C# の文字列リテラルにファイル名が現れるもの (`Frame.Source`、`NavigationService`、`LoadComponent` で URI から読み込まれる可能性があるため)。
  - FAML が未対応の構文 (`x:Uid` など) を含むもの。`App.xaml` が XAML のまま残った場合は、その `StartupUri` のウィンドウも XAML のまま残します。
- **`StartupUri`:** 変換した `App.xaml` の `StartupUri` は、対象のクラスを直接作成するコード (`faml:Startup`) になります。
- **無効にする:** プロジェクト全体は `<FamlUpgradeXaml>false</FamlUpgradeXaml>`、ファイル単位は `<Page Update="Views\Legacy.xaml" FamlUpgrade="false" />` で指定します。
- **制約:** 変換したファイルには XAML ホット リロードが適用されません (必要なら `Debug` 構成だけ無効にしてください)。URI を文字列の連結などで組み立てて読み込むファイルは判定できないため、`FamlUpgrade="false"` を指定してください。F# プロジェクトは対象外です。

`.faml` のソースを手元に残して FAML 構文で開発する場合は、後述の [x2fmigrate](#x2fmigrate) で移行します。

## 対応状況

WinUI 3、UWP、Avalonia は各フレームワーク自身の事前コンパイル (XAML コンパイラーなど) があるため対象外とし、WPF に専念しています。

| バックエンド | 現在の範囲 |
| --- | --- |
| WPF / C# | 参照アセンブリのメタデータから解決する、WPF とサードパーティの任意の型 (コントロール、名前、イベント、Binding、リソース、スタイル、トリガー、アニメーション、テンプレートなど)。.NET 10 (`net10.0-windows`)、.NET 11 (`net11.0-windows`)、.NET Framework 4.8 (`net48`)、4.8.1 (`net481`) に対応します。任意の XAML との完全互換ではありません。 |
| WPF / F# | C# と同じ範囲 (v1.6.0 から)。C# のバックエンドのコードを F# に変換し、生成した基底クラスから F# のコードビハインドが派生します ([F# への対応](#f-への対応))。既存の F# XAML コードビハインドの自動移行は未対応です。 |

### リフレクションによる型の解決 (v1.3.0)

コンパイラーは型ごとの対応表を持たず、プロジェクトの参照アセンブリをリフレクションで調べて、そこからリフレクションを使わない C# を生成します。コマンドライン コンパイラーは `System.Reflection.MetadataLoadContext` でメタデータだけを読み (コードは実行しません。.NET と .NET Framework のどちらの参照アセンブリも読めます)、ソースジェネレーターは Roslyn のコンパイルから同じ情報を得ます (プロジェクト自身の型も解決できます)。ビルド時間は増えますが、次のすべてを WPF の規則どおりに扱えます。

- **型:** `[XmlnsDefinition]` による XML 名前空間 (WPF の名前空間、`http://schemas.modernwpf.com/2019` のようなライブラリーの URI)、`clr-namespace:`。
- **メンバー:** CLR プロパティ、依存関係プロパティ、添付プロパティ (`SetX`/`GetX`)、イベント (ルーティング イベントと添付イベントを含む)。存在しない名前はビルド エラーになります。
- **子要素:** `[ContentProperty]` に従い、コレクションなら追加、それ以外は代入します (`IAddChild` も使用)。プロパティ要素のコレクション (`IList`、`IDictionary`) も型から判断します。
- **リテラル:** プロパティの型と `[TypeConverter]` (プロパティ側を優先) で変換します。長さ (`Auto`、`px`/`in`/`cm`/`pt`)、`Thickness`、`GridLength`、色、ブラシ、フォント、列挙型 (フラグの組み合わせを含む)、数値、`TimeSpan`、`Duration`、コマンドなどはビルド時に定数・コンストラクターへ変換し、それ以外のコンバーターも `new XConverter().ConvertFromInvariantString(...)` として直接呼び出します。生成コードは `TypeDescriptor` もリフレクションも使いません。
- **マークアップ拡張:** `{x:Static}`、`{x:Type}`、`{x:Null}`、`{StaticResource}`、`{DynamicResource}`、`{TemplateBinding}`、`{Binding}`。リソース キーには `{x:Type}`、`{x:Static}`、`ResourceKey=` も書けます (`BasedOn="{StaticResource {x:Type Button}}"`)。`{StaticResource}` は XAML と同じく、外側の要素・スタイル・テンプレート・ディクショナリー、アプリケーション、テーマの順に探します。`Binding` はすべてのオプション (`StringFormat`、`Converter`、`ConverterParameter`、`Source`、`FallbackValue`、`TargetNullValue`、`Delay`、`RelativeSource` の `FindAncestor` など) を、入れ子のマークアップ拡張、`'...'` の引用、`{}` のエスケープとともに受け付けます。テキスト内容 (`<sys:Double x:Key="Size">14</sys:Double>`) にも対応し、空白は XAML と同じく正規化します (`xml:space="preserve"` を除く)。
- **相対パス:** 画像、フォント (`./Fonts/#Name`)、`ResourceDictionary.Source` などの相対パスは、XAML と同じく、マークアップ自身の URI (`pack://application:,,,/<アセンブリ>;component/<フォルダー>/`) を基準に解決します。
- **名前:** `Name` 属性は、`[RuntimeNameProperty]` を持つ型 (`FrameworkElement` など) でだけ `x:Name` として扱います。基底クラスのメンバーと同じ名前の `x:Name` があっても、ルート要素への代入は基底クラスのメンバーに対して行います。`mc:Ignorable` に列挙した名前空間 (`PresentationOptions:Freeze` など)、`xml:lang` (`Language`)、`xml:space` も XAML と同じく扱います。
- **テンプレート:** `FrameworkElementFactory` が扱えない部分 (`Grid.ColumnDefinitions` などのコレクション、`Resources`、CLR プロパティとイベント) は、要素ごとの初期化処理として生成し、テンプレートが作る各インスタンスに適用します。

コマンドライン コンパイラーには、ビルドが参照アセンブリの一覧 (`--references`) を渡します。直接実行した場合は、インストール済みの WPF ランタイムを使用します。同じプロジェクト内の型 (コマンドライン コンパイラーからは見えません) のリテラルは、従来どおり C# コンパイラーがプロパティの型を確定し、実行時にその型の `TypeConverter` で変換します。WPF の `StartupUri` は同じ CLR 名前空間の `MainWindow.xaml` のような単純なファイル名のみ対応し、生成コードでウィンドウを直接作成します (`faml:Startup="名前空間.クラス"` では任意のクラスを指定できます)。要素のテキスト内容 (`<Button>OK</Button>`、`<TextBlock>こんにちは <Bold>世界</Bold></TextBlock>`) は、XAML と同じ空白の規則で内容プロパティ (`TextBlock` は `Text`、インライン要素の中は `Run`) に設定します。

## WPF の使用例

Windows と .NET 10 SDK または .NET 11 SDK が必要です。

```powershell
dotnet build samples/Faml.Sample/Faml.Sample.csproj
dotnet run --project samples/Faml.Sample/Faml.Sample.csproj
```

```xml
<Window
  @xmlns "http://schemas.microsoft.com/winfx/2006/xaml/presentation"
  @xmlns:x "http://schemas.microsoft.com/winfx/2006/xaml"
  x:Class="ExampleApp.MainWindow" Title="MainWindow" Height="450" Width="800">
  <WindowChrome.WindowChrome>
    <WindowChrome CaptionHeight="32" GlassFrameThickness="0" UseAeroCaptionButtons="True" />
  </WindowChrome.WindowChrome>
  <Grid>
    <TextBlock Text="@!Binding(Title, Mode:OneWay)!" />
    <TextBlock Text="Hello, World! @@ChatGPT!" />
  </Grid>
</Window>
```

通常の `xmlns="..."` と、対応範囲の XAML 形式の `{Binding ...}` なども受け付けます。`@xmlns:local !(this.namespace)` は `x:Class` の CLR 名前空間、`@xmlns:extra !ExtraControl.Wpf` は CLR 名前空間 `ExtraControl.Wpf` を表します。必要なアセンブリ参照は利用側で追加してください。`@@` はリテラル属性値中の `@` を表します。リテラル属性値の中に直接書いた改行は、改行として保持します (v1.3.0 以降、CRLF/LF/CR はいずれも LF)。XML と XAML では空白になりますが、FAML では書いたとおりに表示します。マークアップ拡張 (`{...}`) と `@!Binding(...)!` の中の改行は、式の書式として従来どおり空白として扱います。XAML 互換構文への変換では `&#10;` になります。生成された WPF C# は `obj/<Configuration>/<ターゲット フレームワーク>/faml/wpf/` にあります。

### サードパーティ コントロール

WPF バックエンドは特定のライブラリに依存しない汎用の規則で、ModernWpf (ModernWpfUI) や WebView2 などのコントロールを扱えます。

- 型は `xmlns:ui="clr-namespace:ModernWpf.Controls;assembly=ModernWpf.Controls"` のような `clr-namespace:` でも、`http://schemas.modernwpf.com/2019` のような XmlnsDefinition の URI でも指定できます。
- XAML と同じく、`ISupportInitialize` を実装するオブジェクトには `BeginInit`／`EndInit` を呼び出します (ModernWpf の `ThemeResources` などに必要です)。
- `<Application.Resources><ResourceDictionary>` と `ResourceDictionary.MergedDictionaries` に対応しています。
- 既知でないパネルなどの子要素は `IAddChild` で追加します。
- イベント、プロパティ、リテラルの変換は、上記のとおりメタデータから決まります。`Setter`／`Trigger`／`Condition` の `Value` は、依存関係プロパティの型で変換します (`TargetName` がある場合は、その要素の型で `Property` を解決します)。

パッケージを作成するには `dotnet pack src/WPFExtension.FAMLFramework/WPFExtension.FAMLFramework.csproj -c Release` を実行し、WPF プロジェクトに `WPFExtension.FAMLFramework` を参照します。`.faml` は自動検出されます。無効にする場合は `EnableDefaultFamlItems=false` とし、`<Faml Include="..." />` を指定してください。同じクラスを `.xaml` と `.faml` の両方に書くと生成コードが重複します。プロジェクトに残っている `.xaml` は、上記の自動アップグレードの対象です。生成 C# は C# 7.3 以降でコンパイルできます。

### FAML のツールの .NET と配布物

v1.5.0 から版の区分 (v1.2.0 から v1.4.0 までの N10 / N11 / NGlobal) はありません。パッケージ `WPFExtension.FAMLFramework` (`1.6.0`) は、WPF ライブラリー (`net10.0-windows`、`net11.0-windows`、`net481`、`net48`) と、3 種類の FAML のツールを含みます。.NET 10 / 11 と .NET Framework 4.8 / 4.8.1 の WPF に使えます。

| `FamlToolDotNetVersion` | ツール (パッケージ内) | 必要なもの | ソースジェネレーター |
| --- | --- | --- | --- |
| `11` | `tools/net11.0` (コンパイラー、ソースジェネレーター、x2fmigrate) | .NET 11 SDK | あり |
| `10` | `tools/net10.0` (同上) | .NET 10 SDK 以降 | あり |
| `Framework` | `tools/net48` (コンパイラー、x2fmigrate の .NET Framework 4.8 版の実行ファイル) | .NET Framework 4.8 以降 (.NET SDK は不要) | なし (生成ファイル方式) |

- **ツールの選択:** プロジェクト ファイル (または `Directory.Build.props`、`-p:`) で指定します。`Auto` (または未指定) では、.NET 11 SDK でビルドすると `11`、.NET 10 SDK では `10`、.NET SDK がない場合 (旧形式のプロジェクト、.NET 9 以前の SDK) は `Framework` を使用します。選択したツールの SDK がない場合は、理由を示すビルド エラーになります。3 種類のツールは同じコードを生成します (`tests/Faml.CompilerChecks` で、リポジトリのすべての `.faml` について確認しています)。
- **プロジェクト テンプレート:** 「FAML WPF Application」は、作成時のダイアログで .NET 10 / .NET 11 を選択します (インストール済みの最新の SDK を既定で選択)。選択した .NET をターゲット フレームワークと `FamlToolDotNetVersion` に設定します。
- **配布物:** GitHub の Releases で配布します (VSIX、NuGet パッケージ、コマンドライン ツール、QuickLook プラグイン)。
- **バージョン:** `Directory.Build.props` の `FamlReleaseVersion` (`1.6.0`) と `FamlVersionSuffix` (正式版では空。プレリリースでは `beta.1` など) から決まります。NuGet パッケージは `1.6.0`、アセンブリは `1.6.0.0`、VSIX は `1.6.0.1000` です。VSIX のバージョンは数字だけなので、`beta.N` は `1.6.0.N`、`rc.N` と `rc.N.M` は `1.6.0.(100+10N+M)`、正式版は `1.6.0.1000` とし、後のプレリリースと正式版がインストール済みの拡張機能 (v1.6.0-beta.1 は `1.6.0.1`、v1.5.0 は `1.5.0.1000`、v1.4.0 は `1.4.0.10` / `.11` / `.100`) を更新できるようにしています。
- 単体のコマンドライン ツール (`Faml.Compiler`、`x2fmigrate`、[X2CC](src/X2CC/README.md) の `x2cc`) は、.NET 10 版 (.NET 10 がなければ新しいメジャー バージョンで実行。`RollForward=Major`) と .NET Framework 4.8 版を配布します。
- ソースツリーでは、コンパイラー、ソースジェネレーター、x2fmigrate、WPF ライブラリーは .NET 10 版と .NET 11 版の両方を (.NET 10 SDK では .NET 10 版のみを) ビルドし、コンパイラーと x2fmigrate は .NET Framework 4.8 版もビルドします。テストとサンプルは、SDK がビルドできる最新の .NET を対象にします (`FamlToolTargetFramework`)。パッケージの作成には .NET 11 SDK が必要です。
- 過去の配布物: v1.0.0 は .NET Framework 4.8 対応前、v1.1.0 は .NET 11 版のみ、v1.2.0 は非同期ツリー構築の導入前、v1.3.0 は IntelliSense の強化と .NET の選択の導入前、v1.4.0 は XAML の自動アップグレードの導入前です (v1.2.0 から v1.4.0 までは版ごとの配布物)。

### 非同期ツリー構築 (v1.3.0)

WPF の要素は UI スレッドに結び付くため、ウィンドウのツリーそのものを別スレッドでは作れません。v1.3.0 では、FAML が生成する C# を次の 4 つの方法で遅延・非同期化し、UI スレッドが初回フレームまでに行う作業を減らします。

| 技術 | 指定 | 内容 | 無効化 |
| --- | --- | --- | --- |
| リソースの遅延構築 | 自動 (リソース ディクショナリーのすべての項目) | 各リソースを個別のメソッドにコンパイルし、最初に参照されたときに作ります (`ResourceDictionary.OnGettingValue`)。XAML の遅延リソース (BAML の DeferrableContent) と同じ動作ですが、BAML の解析ではなくコンパイル済みのコードで作ります。使わないリソースのコストはかかりません。名前 (`x:Name`) を含む項目はすぐに作ります。 | — |
| バックグラウンドでのリソース先行構築 | `<ResourceDictionary faml:Async="True">` (`Application.Resources`) | UI スレッドは遅延ディクショナリーをすぐに設定し、待ちません。生成された `Main` が `Application` を作る前に専用スレッドを起動し、同じ項目を文書の順に構築して、Freezable は凍結、スタイルとテンプレートは封印したうえで 1 項目ずつ UI スレッドに渡します (封印・凍結した WPF オブジェクトはスレッドに依存しません)。UI スレッドは、渡された項目があればそれを使い、まだなければ自分で作り、同じく凍結・封印します (どちらのスレッドが作っても同じ状態になります)。凍結・封印できないもの、およびそれを参照するスタイルは渡しません。バックグラウンド スレッドの `{StaticResource}` は、そのディクショナリー内だけを探します。 | `FAML_ASYNC=0` (遅延構築のみになります) |
| 部分木の遅延構築 | 要素に `faml:Defer="True"` (`Content` / `Child` の単一の値) | 最初は表示されない部分木 (選択されていないタブの内容など) を、初回フレームの描画後にディスパッチャーの Background 優先度で構築します。先にタブが選択された場合はその時点で構築します。 | `FAML_DEFER=0` |
| 並列事前 JIT | 自動 (生成された `Main`) | UI スレッドの起動と並行して、スレッド プールで他のウィンドウの `InitializeComponent` と遅延部分木の生成コードを JIT コンパイルします。コードのコンパイルだけで、WPF のオブジェクトは作りません。ReadyToRun では効果がありません。 | `FAML_WARMUP=0` |

`Application` ルートには既定で `Main` を生成します。独自の `Main` を使う場合は `faml:Main="False"` を指定します (このとき `faml:Async` の先行構築は `InitializeComponent` の開始時に始まります)。

`faml:` 属性を使うには、`@xmlns:faml "urn:faml"` と `@xmlns:mc "http://schemas.openxmlformats.org/markup-compatibility/2006"` を宣言し、`mc:Ignorable="faml"` を指定します。XAML のツール (デザイナー、XAML 版のビルド) はこの属性を無視します。

`samples/Faml.TaskManager` (MVVM のタスク マネージャー) で、同じマークアップから作った FAML 版と XAML 版の起動時間を比較できます。結果は `samples/Faml.TaskManager/README.md` と `docs/RESULTS.md` を参照してください。

## QuickLook プラグイン (QuickLook.Plugin.FAMLViewer)

[QuickLook](https://github.com/QL-Win/QuickLook) 4.5.0 以降で、`.faml` をスペース キーで表示します。

- **表示内容:** 次の 4 つです。
  - 安全性を確認したうえでの UI のプレビュー。同じフォルダーの `App.faml` のリソースを適用します。`Application` はリソースの一覧で表示します。
  - FAML 独自の構文も区別した色分け。
  - 変換後の XAML。
  - ドキュメントの情報。
- **ビューアーの UI:** ビューアー自体も FAML で書いています。
- **安全性:** プレビューは WPF の表示用の型だけを許可します。コードを実行し得る要素 (`ObjectDataProvider`、`x:Code`、`x:Static`、イベント、独自の型) と外部の参照 (画像やフォントのソース、UNC パス) は取り除いてから読み込みます。
- **詳細:** インストール方法などは `src/QuickLook.Plugin.FAMLViewer/README.md` を参照してください。

## ソースジェネレーターと生成ファイル

型情報は、ソースジェネレーターでは Roslyn のコンパイル、生成ファイル方式ではビルドが渡す参照アセンブリの一覧から得ます。C# の `wpf` バックエンドでは、`FamlToolDotNetVersion` の .NET 以降の SDK のコマンドライン (Core MSBuild) でビルドする場合に、増分ソースジェネレーター (`Faml.Generator`) で C# を生成します。Visual Studio 内のビルド、デザイン時ビルド、.NET Framework 版 MSBuild では、従来どおり `obj/.../faml/<backend>/` に `.g.cs` を生成してコンパイルに追加します。`FamlUseSourceGenerator=false` で常に生成ファイル方式を使用します。F# (`wpf-fsharp`) は常に生成ファイル方式です。

FAML の構文エラーは `FAML001` として報告されます。ソースジェネレーターでも生成ファイル方式でも、`.faml` 上の行と列が診断の位置になります (生成ファイル方式のコンパイラーは `ファイル(行,列): error FAML001: ...` の形式で出力するため、Visual Studio のエラー一覧から該当箇所に移動できます) ([診断の確認用プロジェクト](tests/Faml.SourceGeneratorDiagnostics/Invalid.faml) は意図的にビルドに失敗します)。

## 表示言語

コンパイラー、ソースジェネレーター、x2fmigrate、ビルド (MSBuild のエラー `FAML101`～`FAML110`)、Visual Studio 拡張機能、QuickLook プラグインのメッセージは、日本語と英語で表示できます。

- **既定:** 日本語です。UI の言語 (OS、Visual Studio、コンソール) が英語の場合は英語で表示します。
- **指定:** 環境変数 `FAML_LANGUAGE=ja|en` で指定します。プロジェクト単位では MSBuild のプロパティ `<FamlLanguage>en</FamlLanguage>` (または `-p:FamlLanguage=en`)、コマンドライン ツール (`Faml.Compiler`、`x2fmigrate`) では `--language ja|en` で指定します。
- **コード:** コンパイラーの診断は、どの言語でも `FAML001` です。ビルドのエラーのコードは次のとおりです。

  | コード | 内容 |
  | --- | --- |
  | `FAML101` | `FamlToolDotNetVersion` の値が無効 |
  | `FAML102` | `FamlToolDotNetVersion` に対して .NET SDK が古い |
  | `FAML103` | コンパイラーが見つからない |
  | `FAML104` | ソースジェネレーターに対応していないビルド ホスト |
  | `FAML105` | ソースジェネレーターが見つからない |
  | `FAML106` | 対応していない `FamlBackend` |
  | `FAML107` | `UseWPF` が必要 |
  | `FAML108` | F# プロジェクトでは `wpf-fsharp` の指定が必要 |
  | `FAML109` | `wpf-fsharp` には F# プロジェクトが必要 |
  | `FAML110` | x2fmigrate が見つからない |

- **x2fmigrate のレポート:** `obj\…\faml\xaml\report.txt` の行頭 (`FAML  ` / `XAML  `) はどの言語でも同じで、理由だけを翻訳します。

## F# への対応

F# プロジェクトの `.faml` は F# にコンパイルされます (`FamlBackend=wpf-fsharp`。F# プロジェクトの既定値)。C# と同じコンパイラー (型の解決、リテラルの変換、すべての FAML の機能) が C# のコードを生成し、それを F# に変換するため、F# の出力は C# と同じオブジェクトを構築します。生成ファイルは `obj/.../faml/wpf-fsharp/` の `.g.fs` です。

F# には partial クラスがないため、`x:Class="Example.MainWindow"` の `.faml` からは基底クラス `Example.MainWindowBase` (ルート要素の型から派生) を生成します。コンストラクターが `InitializeComponent` を呼び出し、`x:Name` の要素はフィールド (`x:FieldModifier` の既定は `internal`)、マークアップのイベント ハンドラーは抽象メンバー (`obj * イベント引数 -> unit`) になります。コードビハインド (`MainWindow.faml.fs`) は基底クラスから派生します。

```fsharp
namespace Example

type MainWindow() =
    inherit MainWindowBase()
    override this.OnOk(_sender, _e) = this.Message.Text <- "OK"
```

- **コンパイル順序:** 生成ファイルは、そのコードビハインドの直前に追加されます (それより前のファイルの型、たとえばコンバーターやビュー モデルを、マークアップから使用できます)。コードビハインドのない `.faml` (ハンドラーのないビューなど) からは `MainWindow` クラスも生成し、`Faml` 項目の順に、最初のコードビハインドの前 (コードビハインドがなければ最後のファイルの前) に追加します。コードビハインドのファイル名は `Faml` 項目の `CodeBehind` メタデータで変更できます (`<Faml Include="Views\Main.faml" CodeBehind="Views\Views.fs" />`。複数の `.faml` で共有できます)。
- **Application:** F# のエントリ ポイントはプロジェクトの最後のファイルに記述します (`[<EntryPoint; STAThread>] let main _ = App().Run()`)。`faml:Main` は使えません。`faml:Async` のリソースは `InitializeComponent` からバックグラウンドで構築します。
- **実行時のライブラリー:** C# のバックエンドがクラスごとに生成する補助コードは、F# ではパッケージのライブラリー (`WPFExtension.FAMLFramework.FamlRuntime`) にあります。
- **対象:** .NET 10 / 11 と .NET Framework 4.8 / 4.8.1 の F# WPF プロジェクト。検証は [F# 検証プロジェクト](tests/Faml.FSharpChecks/Faml.FSharpChecks.fsproj) (C# のランタイム検証と同じマークアップ、TaskManager のマークアップのコンパイルを含む) と、パッケージの検証の F# のプロジェクト (.NET 11、.NET 10、.NET Framework 4.8.1、.NET Framework 版のツール) で行います。Visual Studio 拡張機能のテンプレートは C# だけです。

## X2CC (XAML to C# Converter)

[X2CC](src/X2CC/README.md) (`src/X2CC`、`x2cc`) は、WPF の XAML (`x:Class` を持つ Window、UserControl、Application など) を、同じオブジェクト ツリーを WPF の API で構築する C# の partial クラス (`<名前>.g.cs`) に変換します。型、メンバー、リテラルは変換時に参照アセンブリから解決します。出力は WPF だけに依存し (BAML、実行時の XAML の解析、FAML のライブラリーは不要)、XAML の代わりにプロジェクトに追加すると、コードビハインドはそのまま動作します。内部では FAML のコンパイラーを使いますが、`.faml` は作りません。

```powershell
x2cc MainWindow.xaml App.xaml --output Generated --assembly MyApp
x2cc --project MyApp.csproj --output MyApp.x2cc
```

プロジェクト単位では、プロジェクトの `Page` と `ApplicationDefinition` をすべて変換し、参照、アセンブリ名、`StartupUri` をプロジェクトから決めます。検証 (`tests/X2CC/check.ps1`) では、TaskManager の XAML 版を X2CC で変換し、XAML を除いたプロジェクトを .NET と .NET Framework 4.8.1 でビルドして、UI の表示の完了を確認します。

## Visual Studio 2026 拡張機能 (FAML エディターとプレビュー)

[FAML Tools](src/Faml.VisualStudio/README.md) (`src/Faml.VisualStudio`) は、WPF の `.faml` を FAML 構文のまま編集するための VSIX です。

- **FAML エディター**: FAML 構文を色分けします。FAML 構文はエラーとして扱いません。FAML 構文の誤りと XML の誤りは、FAML 上の位置に表示します。
- **プレビュー**: FAML を内部で XAML に変換し、Visual Studio の XAML デザイナー (`.xaml` と同じデザイナー) に渡します。`.faml` を開くと隣に自動で表示され、編集に追従します。プレビューはデザイン画面だけを表示し (コードは FAML エディターで編集)、デザイナーでの変更は FAML 構文のまま `.faml` に書き戻します。
- **IntelliSense と入力支援**: プロジェクトの参照アセンブリの型情報による補完 (要素名、親要素のプロパティ要素、`</` の後の終了タグ、プロパティ、イベント、添付プロパティ)、終了タグの自動挿入、自動インデントを提供します。存在しない型・プロパティ・イベント・プロパティ要素は、入力中に波線で表示します。
- **プロジェクト テンプレート**: 「FAML WPF Application」(作成時に .NET 10 / .NET 11 を選択)。FAML 構文で作成されます。

## x2fmigrate

`dotnet build src/x2fmigrate/x2fmigrate.csproj -c Release` で `x2fmigrate.exe` を生成します。現段階の自動移行対象は **C# WPF の限定サブセット**で、SDK 形式の `net10.0-windows`、`net11.0-windows`、`net48`、`net481` と、旧形式の .NET Framework 4.8／4.8.1 プロジェクトです (旧形式には Visual Studio の MSBuild が必要です)。F# やマルチターゲットの自動移行は未対応で、元のターゲットフレームワークは変更しません。オプションの詳細は [x2fmigrate](src/x2fmigrate/README.md) を参照してください。

```powershell
src/x2fmigrate/bin/Release/net10.0/x2fmigrate.exe C:\path\App.csproj --output C:\path\App-faml
```

ビルド時の自動アップグレードとは異なり、`.faml` のソースを作ります。移行元を変更せず、新しいディレクトリのコピーで FAML 化とビルドを行い、ビルド成功時のみ出力先を公開します。出力先が存在する場合は上書きしません。生成プロジェクトは現在、このソースツリーの FAML フレームワークに絶対パスで参照するため、移動先でも利用するには参照の調整が必要です。ビルド成功は UI の動作保証ではありません。

## 検証

GitHub Actions ([`.github/workflows/verify.yml`](.github/workflows/verify.yml)) が、`main` と `dev` への push、プル リクエスト、`v*` タグ、手動実行のたびに、Windows Server 2025 (Visual Studio 2026) のランナーで次を実行します。

- **Regression checks:** `tests/run-all.ps1` の全検証 (パッケージの検証を含む)。結果はジョブの概要に表として表示し、各検証の出力は成果物 `check-logs` に保存します。QuickLook の検証は、ランナーに QuickLook がないため実行を省略します。
- **Build deliverables:** NuGet パッケージ、VSIX、コマンドライン ツールをビルドし、バージョン (`FamlPackageVersion`、`FamlVsixVersion`) を確認して、SHA-256 とともに成果物 `faml-<バージョン>` として保存します。リリースは作成しません。

ローカルでは次のとおり実行します。

- `pwsh -NoProfile -File tests/run-all.ps1` (以下の検証を一括実行。`-SkipPackageCheck` でパッケージの検証を省略)
- `pwsh -NoProfile -File tests/Faml.PackageChecks/check.ps1` (パッケージ、テンプレートのプロジェクト、通常の WPF プロジェクトを、.NET 10 SDK と .NET 11 SDK のそれぞれだけでビルドして実行)
- `dotnet build tests/Faml.XamlUpgradeChecks -c Release` の後に `bin/Release/<TFM>/XamlUpgradeChecks.exe` (通常の WPF の XAML の自動アップグレード。.NET と .NET Framework 4.8.1)
- `dotnet run --project tests/Faml.RuntimeChecks/Faml.RuntimeChecks.csproj -c Release`
- `pwsh -NoProfile -File tests/Faml.CompilerChecks/check.ps1`
- `dotnet run --project tests/Faml.FSharpChecks/Faml.FSharpChecks.fsproj -c Release` (F# への対応。C# のランタイム検証と同じマークアップ、TaskManager のマークアップのコンパイル)
- `dotnet run --project tests/Faml.WpfLiteralChecks/Faml.WpfLiteralChecks.csproj -c Release`
- `dotnet run --project tests/Faml.CSharp73Checks/Faml.CSharp73Checks.csproj -c Release` (TaskManager とランタイム検証の FAML から生成した C# の 7.3 構文。.NET Framework のプロジェクトの既定の言語バージョン)
- `dotnet run --project tests/Faml.ModernWpfChecks -c Release` (ModernWpfUI。同一のマークアップの XAML 版と結果を比較)
- `dotnet run --project tests/Faml.WebView2Checks -c Release` (WebView2 と WebView2CompositionControl。ウィンドウを短時間表示)
- `pwsh -NoProfile -File tests/x2fmigrate/check.ps1`
- `pwsh -NoProfile -File tests/X2CC/check.ps1` (X2CC。TaskManager の XAML 版を C# に変換し、XAML なしでビルドして実行)
- `dotnet run --project tests/Faml.XamlSyntaxChecks -c Release` (XAML 互換構文への変換とテンプレート)
- [Visual Studio 拡張機能の検証](src/Faml.VisualStudio/README.md)
- [小規模 WPF ツリーの性能測定](tests/Faml.Benchmark/README.md)

.NET Framework 4.8 / 4.8.1 の WPF は、XAML の自動アップグレードの検証 (`net481`、`net48`)、TaskManager (`net481`)、パッケージの検証 (`net48`、`net481`、Visual Studio の MSBuild による旧形式のプロジェクト) で確認しています。通常のテストは非表示のオブジェクトを確認し、起動テストのみウィンドウを短時間表示します。

## ライセンス

FAML は [MIT ライセンス](LICENSE) で公開しています (Copyright (c) 2026 rk0exn)。

- **同梱するサードパーティのコンポーネント:** NuGet パッケージとコマンドライン ツールには、.NET のライブラリー (`System.Reflection.MetadataLoadContext`、`System.Text.Json` など) と、.NET Framework 4.8 版の実行ファイルに組み込まれる PolySharp の生成コードが含まれます。いずれも MIT ライセンスです。一覧と通知は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) にあり、配布物にも同梱しています。
- **ビルドとテストにだけ使うもの:** Visual Studio SDK (`Microsoft.VSSDK.BuildTools` など。Microsoft Visual Studio Add-ons and Extensions のライセンス。これが含むツールの通知には Apache-2.0、MPL-2.0 などのライセンスが記載されています)、Roslyn、テストとサンプルのパッケージ (ModernWpfUI、WebView2) は配布物に含めません。Visual Studio 拡張機能には FAML 自身のファイルだけを含めます (GitHub Actions で確認しています)。
- **QuickLook プラグイン:** QuickLook (`QuickLook.Common`、GPL-3.0) は同梱せず、インストール済みの QuickLook が読み込みます。MIT ライセンスは GPL-3.0 と両立します。
