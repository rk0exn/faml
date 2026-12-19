# FAML 成果報告

最終更新: 2026-12-19 / 検証環境: Windows 11 Pro (10.0.26300)、.NET SDK 11.0.100、16 論理プロセッサ

## v1.6.0: 正式リリース (2026-12-19)

v1.6.0 の正式版です。機能は v1.6.0-beta.1 と同じで、NuGet パッケージは `1.6.0`、VSIX は `1.6.0.1000` (v1.6.0-beta.1 の `1.6.0.1` と v1.5.0 の `1.5.0.1000` を更新) です。安定版として `main` ブランチに含め、GitHub の Releases の最新版 (Latest) にしました。

**セキュリティ更新。** リリースのビルドで NuGet が `System.Text.Json` 10.0.15 の既知の脆弱性 (NU1903) を報告しました。v1.6.0-beta.1 の公開後 (2026-12-10、12-11) に発表された .NET のサービス拒否の脆弱性 2 件 (CVE-2026-128145 / GHSA-jhxf-6qff-p2jg、CVE-2026-136570 / GHSA-mr7c-36pq-2g89。深刻度は高、修正版は 10.0.16 / 11.0.1) です。配布物では、.NET Framework 4.8 版のツール (`x2fmigrate.exe`、`x2cc.exe`) が同梱する `System.Text.Json` が対象でした。.NET の 10.0.15 のパッケージの参照をすべて 10.0.16 に更新し (ツールの推移的な依存関係もすべて 10.0.16)、`THIRD-PARTY-NOTICES.dotnet.txt` を 10.0.16 のパッケージの通知 (ICU の通知が追加) に更新しました。`dotnet list package --vulnerable --include-transitive` では、残るのは Visual Studio 拡張機能のビルド時だけの参照 (Visual Studio SDK の推移的な `System.Text.Json` 10.0.10。VSIX には含まれない) だけです。

検証は v1.6.0-beta.1 と同じ `tests/run-all.ps1` の全 15 項目で、ローカルと GitHub Actions の両方で成功しています。

## v1.6.0-beta.1: F# の完全対応と X2CC (2026-12-05)

v1.6.0 の最初のプレリリースです (`dev` ブランチ。`main` は安定版のリリースだけ)。NuGet パッケージは `1.6.0-beta.1`、VSIX は `1.6.0.1` です。

**F# の完全対応。** 試作の F# ビルダー (Window と UserControl のルート、少数のプロパティ、パスと Mode だけの Binding) を、C# のバックエンドと同じ範囲の F# のバックエンドに置き換えました。

| 項目 | 内容 |
| --- | --- |
| 方式 | C# のバックエンド (WpfCompiler) が生成する C# の文 (既知の小さな部分集合) を F# に変換 (`CSharpToFSharp`)。型の解決、リテラルの変換、すべての FAML の機能が C# と共通になり、F# の出力は C# と同じオブジェクトを構築します。部分集合の外の構文は誤って変換せず、内部エラーにします。 |
| クラス | F# に partial クラスがないため、`x:Class` の `X` に対して基底クラス `XBase` (コンストラクターが `InitializeComponent` を呼ぶ) を生成し、`x:Name` はフィールド、イベント ハンドラーは抽象メンバー (`obj * <デリゲートの引数の型> -> unit`) にします。コードビハインドがなければ `X` も生成します。 |
| 補助コード | C# がクラスごとに生成する補助コード (リソースの検索、遅延リソース、`faml:Defer`、`faml:Async`、テンプレートの初期化子、実行時のリテラルの変換) は、ライブラリーの `FamlRuntime` などに移しました (F# 用)。 |
| ビルド | F# プロジェクトの既定は `wpf-fsharp`。生成ファイルはコードビハインドの直前 (コードビハインドのないものは最初のコードビハインドの前) にコンパイル順序を合わせます。`CodeBehind` メタデータでコードビハインドを指定できます。 |

検証: `tests/Faml.FSharpChecks` (F# の WPF アプリ) で、C# のランタイム検証と同じマークアップ (WindowChrome、遅延リソース、テンプレートの初期化子など) と、スタイル、EventSetter、テンプレートのトリガーと TemplateBinding、DataTemplate とこのプロジェクトのコンバーター、RelativeSource・ElementName・StringFormat の Binding、DynamicResource、`x:Static`、`x:Type`、インラインの内容、`faml:Defer`、`faml:Async` (凍結・封印の確認を含む)、コードビハインドのないユーザー コントロール、プロジェクト自身のコントロールの実行時のリテラルを確認しています。TaskManager のマークアップ (App、MainWindow、MessageDialog: `faml:Async` のリソース、多数のテンプレートとトリガー、`faml:Defer`、C# のライブラリーのコントロール) も F# にコンパイルされます。パッケージの検証には、パッケージを参照する F# のプロジェクト (.NET 11、.NET 10、.NET Framework 4.8.1、.NET Framework 版のツール) のビルドと実行を加えました。C# の出力は変わりません (`Faml.CompilerChecks`)。

**X2CC (XAML to C# Converter)。** XAML を C# に変換する新しいツール (`src/X2CC`、`x2cc`) です。XAML を FAML (中間形式) に変換するフロント エンド (`XamlToFaml`。x2fmigrate から共通化) と、WPF のバックエンドの単独 (standalone) モード (テンプレートの Track を入れ子のクラスとして生成し、FAML のライブラリーに依存しない) で構成します。ファイル単位とプロジェクト単位 (参照、アセンブリ名、`StartupUri` をプロジェクトから決定) で変換します。

検証: `tests/X2CC/check.ps1` で、TaskManager の XAML 版をプロジェクト単位で変換し、XAML を除いた (`EnableDefaultPageItems=false`) プロジェクトを .NET 11 と .NET Framework 4.8.1 でビルドして起動しました。BAML は作られず、どちらも UI の表示を完了しました (`--startup-probe` が正常終了)。.NET 版と .NET Framework 版の X2CC の出力は一致します。

**生成ファイルの場所。** 生成ファイル方式の出力 (`obj/.../faml/<backend>/`) をプロジェクト内のフォルダー (リンクされたファイルは `Link`) ごとに分けました。従来は、明示的に指定した異なるフォルダーの同じ名前の `.faml` が同じ出力ファイルを使っていました。

## v1.5.0: 正式リリースと MIT ライセンス (2026-12-05)

v1.5.0 の正式版です。機能は v1.5.0-rc.2.1 と同じで、NuGet パッケージは `1.5.0`、VSIX は `1.5.0.1000` です。FAML を MIT ライセンス (GitHub のテンプレート、`Copyright (c) 2026 rk0exn`) で公開し、ライセンスの情報を配布物に含めました。

| 配布物 | ライセンスの情報 |
| --- | --- |
| NuGet パッケージ | `<license type="expression">MIT</license>`、`LICENSE`、`THIRD-PARTY-NOTICES.md`、`THIRD-PARTY-NOTICES.dotnet.txt` |
| VSIX | マニフェストの `License` (`LICENSE.txt`。インストール時に表示)、`MoreInfo` (リポジトリ) |
| QuickLook プラグイン | `LICENSE` |
| コマンドライン ツール、ドキュメント | `LICENSE`、`THIRD-PARTY-NOTICES.md`、`THIRD-PARTY-NOTICES.dotnet.txt` |

依存関係のライセンスは、復元したすべての NuGet パッケージの nuspec と通知ファイルで確認しました。配布物に含まれるサードパーティのコンポーネントは、ツールが使う .NET のライブラリー (12 個。dotnet/runtime と dotnet/maintenance-packages、MIT) と、.NET Framework 4.8 版の実行ファイルに組み込まれる PolySharp の生成コード (MIT) だけで、その通知を `THIRD-PARTY-NOTICES.md` に記載しました。MIT 以外のライセンス (Microsoft Visual Studio Add-ons and Extensions、`Microsoft.VSSDK.BuildTools` が含むツールの通知にある Apache-2.0 / MPL-2.0、Visual Studio の依存パッケージの通知にある BSD-3-Clause など) は Visual Studio 拡張機能のビルド時の参照だけにあり、配布物には含まれません。ただし VSIX に Visual Studio SDK のコンテンツ ファイル (`Microsoft.VisualStudio.Shell.Styles` の `NativeMethods.txt`) が入っていたため、取り除きました (`ExcludeAssets="runtime;contentFiles"`)。GitHub Actions は VSIX が FAML 自身のファイルだけを含むこと、`tests/Faml.PackageChecks` はパッケージのライセンスと、ツールのすべてのサードパーティのアセンブリが `THIRD-PARTY-NOTICES.md` に記載されていることを確認します。

v1.5.0-beta.1 の NuGet パッケージもバージョンが `1.5.0` でした。beta.1 のパッケージを使用したことがある環境では、NuGet のキャッシュ (`%USERPROFILE%\.nuget\packages\wpfextension.famlframework\1.5.0`) を削除してから正式版を復元してください (キャッシュにある同じバージョンのパッケージが優先されるため)。

## v1.5.0-rc.2.1: 作成者 (2026-12-05)

配布物の作成者を `rk0exn` に統一しました。NuGet パッケージの `authors` (従来はパッケージ ID)、全アセンブリの会社名 (従来はアセンブリ名) と著作権 (`Copyright (c) 2026 rk0exn`、従来は空)、VSIX の発行者 (従来は `FAML`) が対象で、`Directory.Build.props` で一括して設定します。機能は v1.5.0-rc.2 と同じです。バージョンの枝番 (`rc.N.M`) に対応するため、VSIX のバージョンを `rc.N.M` → `1.5.0.(100+10N+M)` としました (rc.2.1 は `1.5.0.121`。配布済みの rc.2 の `1.5.0.102` より大きく、正式版の `1.5.0.1000` より小さい)。NuGet パッケージは `1.5.0-rc.2.1` です。

## v1.5.0-rc.2: 脆弱性の修正 (2026-12-05)

QuickLook プラグインのプレビューは、ダウンロードしたファイルを含む任意の `.faml` を QuickLook のプロセス内で XAML として読み込むため、許可した WPF の型と無害なマークアップ以外を取り除いてから読み込みます。この確認に 2 件の欠陥が見つかり、修正しました。

| 欠陥 | 影響 | 修正 |
| --- | --- | --- |
| 色の値 `ContextColor <URI> 1,0,0,0` を取り除いていなかった (属性、Setter の値、プロパティ要素、テキスト内容、Binding の `FallbackValue`) | WPF の `ColorConverter` が色プロファイルを URI から読み込むため、プレビューするだけで任意の URL・ファイル共有に接続。UNC パスでは Windows の資格情報 (NTLM) が送られる | 文字列・`object` のまま使われる値を除き、`ContextColor` を含む値を取り除く (大文字・小文字を問わない) |
| マークアップ拡張の許可リストが ASCII 文字の名前だけを判定していた | `xmlns:é` を XAML または WPF の名前空間に対応付けた `{é:Static …}`、`{é:Reference …}`、`{é:ThemeDictionary …}` などが取り除かれずに評価される | `{` に続く名前を文字の種類によらず判定 (数字で始まる書式項目 `{0:N0}` は対象外)。値の中のプレフィックスの判定も同様 |

検証: 修正前のプラグインで、ローカルの HTTP サーバーへの要求が 4 種類の書き方すべてで発生すること、ASCII 以外のプレフィックスの `x:Static` と `x:Reference` が評価されることを確認し、修正後はいずれも起きないことを確認しました。`tests/QuickLook.FAMLViewerChecks` に両方の検証を追加し、リポジトリのすべての `.faml` のプレビュー結果が修正前と同じであることも確認しています。NuGet パッケージの依存関係には既知の脆弱性はありません (`dotnet list package --vulnerable --include-transitive`)。NuGet パッケージは `1.5.0-rc.2`、VSIX は `1.5.0.102` です。

## v1.5.0-rc.1 (2026-12-05)

v1.5.0 のリリース候補です。機能は v1.5.0-beta.3 と同じで、NuGet パッケージは `1.5.0-rc.1`、VSIX は `1.5.0.101` です。検証はリポジトリ内の入力だけで行い、`tests/run-all.ps1` の 14 項目が手元と GitHub Actions の両方で合格しています (次節)。

## NxConsole に依存する検証の撤去 (2026-12-05)

リポジトリにない NxConsole のソースを使う検証 (`Faml.NxConsoleChecks`、`Faml.NxConsoleXamlChecks`、`Faml.Net48Checks`、`Faml.Net481Checks`) を撤去しました。どの環境でも同じ検証を実行できるよう、`tests/run-all.ps1` と GitHub Actions はリポジトリ内の入力だけを使います。`Faml.CSharp73Checks` は、TaskManager とランタイム検証の FAML (5 ファイル) から生成した C# を C# 7.3 で検証するように変更しました。.NET Framework 4.8 / 4.8.1 の WPF は、XAML の自動アップグレードの検証 (`net481`、`net48`)、TaskManager (`net481`)、パッケージの検証 (`net48`、`net481`、旧形式のプロジェクト) で引き続き確認しています。以下の各節の NxConsole による検証結果は、実施時点の記録です。

## v1.5.0-beta.2 (開発中)

- **GitHub Actions による検証:** `.github/workflows/verify.yml` が Windows Server 2025 (Visual Studio 2026) のランナーで `tests/run-all.ps1` の全検証 (パッケージの検証を含む) と、配布物 (NuGet パッケージ、VSIX、コマンドライン ツール) のビルドを実行します。結果はジョブの概要に、各検証の出力と配布物はワークフローの成果物に残ります。リリースは作成しません。
- **バージョン:** プレリリースの識別子を `FamlVersionSuffix` (`beta.2`) として分けました。NuGet パッケージは `1.5.0-beta.2`、VSIX は `1.5.0.2` です (VSIX は数字だけのため、`beta.N` → `.N`、`rc.N` → `.(100+N)`、正式版 → `.1000`)。v1.5.0-beta.1 はパッケージと VSIX をともに `1.5.0` として配布したため、正式版と区別できませんでした。

## v1.5.0 (2026-12-04)

v1.5.0 は、通常の WPF アプリを変更せずに FAML の実行性能へ移行できるようにしたリリースです。版の区分 (N10 / N11 / NGlobal) はなくなりました。

- **XAML の自動アップグレード:** `WPFExtension.FAMLFramework` を参照する C# の WPF プロジェクトでは、ビルド時に x2fmigrate (`--build`) が XAML を FAML に変換し、同じプロセスで FAML コンパイラーがコンパイルします。プロジェクト、コードビハインド、Visual Studio の編集体験は通常の WPF のままです (デザイン時ビルドでは変換しません)。
  - **安全側の判定:** `x:Class` のないファイル、`ResourceDictionary`、ファイル名がほかのマークアップや C# の文字列リテラルに現れるファイル (URI で BAML として読み込まれる可能性があるため)、FAML が未対応の構文を含むファイルは XAML のまま残します。XAML のまま残る `App.xaml` の `StartupUri` の対象も残します。判定は `obj\…\faml\xaml\report.txt` に記録します。
  - **行番号の保持:** 変換は行を動かさないテキスト変換で行います。FAML の診断はもとの XAML の行を指します。
  - **増分:** 変更がなければ x2fmigrate は起動せず、変更があっても、変わったファイルだけを変換・コンパイルします。WPF の一時アセンブリ (`*_wpftmp`) では再実行しません。
- **コンパイラー:** 要素のテキスト内容 (XAML と同じ空白の規則。`TextBlock` は `Text`、インライン要素の中は `Run`、`ItemsControl` は文字列の項目)、`x:ClassModifier`、`x:FieldModifier`、`faml:Startup` に対応しました。インライン内容の構造は、実行時の `XamlReader` が作るものと一致することを確認しています。
- **.NET Framework 版のツール:** コンパイラーと x2fmigrate を .NET Framework 4.8 向けにもビルドし、パッケージの `tools/net48` に同梱しました (`FamlToolDotNetVersion=Framework`。.NET SDK がない場合の `Auto` の選択)。.NET 版と同じソースから作り、リポジトリのすべての `.faml` と XAML の変換結果について、生成コードがバイト単位で一致します。
- **修正:** `-p:FamlToolDotNetVersion=Auto` のようにグローバル プロパティで指定すると、プロパティを書き換えられずにエラーになっていた問題 (v1.4.0 から) を修正しました。

**効果の測定:** TaskManager の XAML 版 (`samples/Faml.TaskManager/TaskManager.Xaml`) の XAML とコードを一切変えず、FAML のパッケージの参照だけを加えたビルド (3 ファイルすべてが FAML に変換) を、XAML 版と、FAML で書いた版と比較しました。起動から最初のフレームまでの時間 (`--startup-probe`、Release、JIT、交互に 12 回起動して最初の 2 回を除いた 10 回の中央値) は次のとおりです。

| ランタイム | XAML (変更なし) | XAML + FAML のパッケージ | FAML (`.faml` で記述) |
| --- | --- | --- | --- |
| .NET 11 | 876 ms | **763 ms (−13%)** | 764 ms |
| .NET Framework 4.8.1 | 458 ms | 476 ms (+4%) | 471 ms |

自動アップグレードは、手で FAML に書き直した場合と同じ性能になります。.NET 11 では XAML より 13% 速くなります。.NET Framework 4.8.1 では、FAML 版は XAML 版と同等かわずかに遅く (従来の測定と同じ傾向)、この差は自動アップグレードによるものではありません。

検証 (`tests/run-all.ps1`、`tests/Faml.PackageChecks`):

- `tests/Faml.XamlUpgradeChecks` (通常の WPF アプリ。`net11.0-windows`、`net481`、`net48` × .NET 版と .NET Framework 版のツール): `App`、`MainWindow`、ユーザー コントロールが FAML に、`x:Uid` を含むウィンドウ、URI で読み込むページ、リソース ディクショナリーが XAML (BAML) になること、`StartupUri`、マージしたディクショナリー、スタイル、`Binding`、`Click`、`x:FieldModifier`、テキスト内容が XAML と同じ結果になること、XAML のページが FAML のユーザー コントロールを使えることを、実行して確認しています。
- `tests/Faml.PackageChecks`: 作成したパッケージを使い、通常の WPF アプリ (.NET 10 / 11、.NET Framework 4.8 / 4.8.1、.NET 版と .NET Framework 版のツール、`dotnet build` と Visual Studio の MSBuild、旧形式の .NET Framework 4.8 プロジェクト) と、テンプレートのプロジェクト (.NET Framework 版のツールを含む) をビルドして実行しています。

## v1.4.0 (2026-12-04)

v1.4.0 は共通版 (NGlobal) のみを配布します。

- **NGlobal で使用する .NET の選択:** `FamlToolDotNetVersion` (`10` / `11` / `Auto`) を追加しました。プロジェクト テンプレートは作成時のダイアログで、x2fmigrate は `--faml-dotnet` で指定します。`tests/Faml.PackageChecks` で、実際のパッケージとテンプレートのプロジェクトを使い、次を確認しています。
  - .NET 11 SDK で `10` を指定すると .NET 10 版のツール、`Auto` では .NET 11 版のツールでビルドし、アプリが動作すること。
  - .NET 10 SDK で `11` を指定した場合と、N10／N11 のパッケージで別の .NET を指定した場合に、理由を示すエラーになること。
- **IntelliSense と入力支援:** 終了タグの補完 (`</`)、終了タグの自動挿入、自動インデント、プロパティ要素の補完、存在しない型・メンバー・プロパティ要素の入力中の検出を追加しました。`tests/Faml.XamlSyntaxChecks` で、リポジトリのすべての `.faml` に誤検出がないことと、ModernWpf を参照するプロジェクトの型の解決を確認しています。
- **不具合の一括修正:** 下記のとおりです。

## 不具合の一括修正 (2026-12-04)

コンパイラー、QuickLook プラグイン、Visual Studio 拡張機能、TaskManager サンプルをレビューし、再現実験で確認した不具合をすべて修正しました。修正内容はそれぞれ回帰テストに追加しています。

- **コンパイラー:** 主な修正は次のとおりです。
  - 遅延ディクショナリーが `Source` で読み込んだ BAML の項目を返さなかった問題 (`KeyRecord` が返っていました)。
  - テンプレート要素のプロパティ要素 (`<Button.Content><TextBlock/>`) が実行時例外になる問題。インスタンスごとに作成するようにしました。
  - `{StaticResource}` がスタイル、テンプレート、ディクショナリー、テーマのリソースを探さなかった問題。
  - `faml:Async` のバックグラウンド スレッドが UI スレッドのリソースを作成してしまう問題。
  - リソース キーの入れ子のマークアップ拡張 (`{StaticResource {x:Type Button}}`)。
  - `Condition` の `Value` が失われる問題、テンプレート内の `x:Name`、`EventSetter`、`SourceName`。
  - 基底クラスのメンバーと同名の `x:Name`、列挙型の数値と範囲、`FontWeight="700"`、`mc:Ignorable`、`xml:lang`、テキスト内容の空白、U+2028 を含む文字列、C# のキーワードの名前。
  - 相対 URI をマークアップの位置を基準に解決するようにしました。
  - `Binding` のすべてのオプション (`StringFormat`、`Converter`、`FindAncestor` など) に対応しました。
  - 診断を `ファイル(行,列)` 形式で出力するようにし、`faml:Main="False"` を追加しました。
- **QuickLook プラグイン:** プレビューの安全性を強化しました。
  - プロパティ要素、テキスト内容、Setter の値に書かれた外部参照も除外します。
  - `FrameworkElementFactory`、イベントで開始するアニメーション、プレビュー外を参照する Binding、ポップアップを開く設定を除外します。
  - 入れ子の深さを制限し、プレビューへの入力を無効にしました。
  - 除外一覧の FAML 行番号、`@@` の二重デコード、大きなファイルの扱い、読み込めないファイルを修正しました。
- **Visual Studio 拡張機能:** 次の点を修正しました。
  - XAML 互換変換での入れ子の括弧と引用符を含む `@!Binding(...)!`。
  - `@@` のデコード。
  - CR/LF の位置計算と補完の文脈判定。
  - 複数行にわたる `@xmlns` の行番号。
- **TaskManager:** 次の点を修正しました。
  - CPU アフィニティを制限した場合の CPU 使用率。
  - PID の再利用で別のプロセスを終了する可能性。
  - パスを取得できないプロセスでの「ファイルの場所を開く」。
  - クリップボードの競合。
  - 失敗した取得の後のサンプラーの状態。
  - 一時停止の扱い、CPU グラフの最初の 0%、ベンチマークの対象ランタイムの表示。
  - タイトル バーの上端からのサイズ変更。
  - XAML 版の生成を、拡張機能と同じ変換に統一しました。
- **修正後の起動時間 (.NET 11、JIT、各 20 回を 2 セット):** 初回フレームは FAML 811.9 ms／801.5 ms、XAML 917.3 ms／918.2 ms で、FAML が 11.5%／12.7% 速い結果でした。v1.3.0 の計測 (−14.3%) よりやや小さい差です。ただし、この日は XAML 側も 3〜4% 遅く、環境による変動を含みます。`faml:Async` の項目を UI スレッドで作った場合も凍結・封印する処理 (動作を確定させるための修正) が、わずかに影響している可能性があります。

## .NET Framework 4.8 の追加対応 (2026-12-02)

`WPFExtension.FAMLFramework` に `net48` アセットを追加しました。生成 C# は C# 7.3 と互換で、SDK 形式と旧形式の .NET Framework 4.8 WPF プロジェクトを、ターゲット フレームワークや `LangVersion` を変更せずに移行できます。SDK 形式の Source Generator と、Visual Studio MSBuild による `.g.cs` フォールバックの両方を検証しています。

`tests/Faml.Net48Checks` では、NxConsole の実際の XAML と C# を .NET Framework 4.8 の参照アセンブリに対してコンパイルし、Binding、リソース、テンプレート、イベントとアプリ起動を確認しました。独立した NuGet 利用プロジェクトでも、既定の C# 7.3 でビルドと起動を確認しています。実行に使用したマシンには .NET Framework 4.8.1 系がインストールされているため、**4.8 のみの環境での実行は未検証**です。この検証は 2026-12-05 に撤去しました (冒頭の節を参照)。

`tests/Faml.XamlSyntaxChecks` は、意図的に不正な診断用 FAML ファイルを正常入力として扱って失敗していたため、期待される診断を検証するよう修正しました。

## 要旨

FAML は、XML 系マークアップをビルド時に C# または F# に変換し、実行時のマークアップ解析なしで WPF の UI ツリーを構築します。WPF では実アプリ (NxConsole) の XAML をそのままコンパイルし、通常の XAML/BAML と同じ検証項目を満たしました。小規模ツリーのウォーム構築では XAML の約 1/4 の時間と約 1/4 のアロケーションでした。さらにソースジェネレーターの統合、.NET Framework 4.8.1 への対応、既存プロジェクトの自動移行ツール、Visual Studio 拡張機能まで実装しています。

WPF / C# は実用検証に進める段階にあります。WinUI 3、UWP、Avalonia は各フレームワーク自身の事前コンパイルがあるため対象外とし、2026-12-02 にこれらのバックエンドを削除して WPF に専念する構成にしました (削除前のソースは `S:\source\faml-nonwpf-backup-2026-12-02.zip` に保存)。

## v1.3.0: リフレクションによるコンパイルと、遅延・非同期のツリー構築 (2026-12-03)

### リフレクションによるコンパイル

コンパイラーは型ごとの対応表 (旧 `WpfLiteral`) を廃止しました。参照アセンブリをリフレクションで調べ、そこからリフレクションを使わない C# を生成します。

- **読み取り:** コマンドライン コンパイラーは `MetadataLoadContext` でメタデータだけを読みます。ソースジェネレーターは Roslyn のコンパイルから同じモデル (`FamlTypes.cs`) を作ります。
- **解決する対象:** 型 (`[XmlnsDefinition]` と `clr-namespace:`)、プロパティ、添付プロパティ、イベント、`[ContentProperty]`、コレクション、`[TypeConverter]`。
- **追加で使えるようになった構文:**
  - `{x:Static}`
  - テキスト内容 (`<sys:Double>14</sys:Double>`)
  - アニメーション (`EventTrigger`、`Storyboard`)
  - ライブラリーの XML 名前空間 URI
  - テンプレート内のコレクション (`Grid.ColumnDefinitions` など。インスタンスごとの初期化処理として生成)
- **ビルド エラー:** 存在しないプロパティや型、不正なリテラルはビルド エラーになります。
- **実行時の変換:** リテラルはすべてビルド時に定数とコンストラクターへ変換し、生成コードは `TypeDescriptor` を使いません。実行時の変換が残るのは、コマンドライン コンパイラーから見えない同じプロジェクト内の型だけです。
- **コンパイル時間:** 1 ファイルあたり約 0.8 秒です (コマンドライン)。

### 遅延・非同期のツリー構築

WPF の要素は UI スレッドに結び付くため、ツリーそのものは UI スレッドで作ります。その他の部分を、ビルド時に UI の全体が分かる FAML の性質を利用して、遅延化・並列化しました。

| 技術 | 指定 | 無効化 |
| --- | --- | --- |
| リソースの遅延構築: 各リソースを個別のメソッドにコンパイルし、最初に参照されたときに作ります (`ResourceDictionary.OnGettingValue`)。 | 自動 | — |
| バックグラウンドでのリソース先行構築: UI スレッドは遅延ディクショナリーを設定して待ちません。専用スレッドが同じ項目を順に構築し、凍結・封印して 1 項目ずつ渡します。UI スレッドは、渡されていればそれを使い、なければ自分で作ります。 | `<ResourceDictionary faml:Async="True">` (`Application.Resources`) | `FAML_ASYNC=0` |
| 部分木の遅延構築: 初回フレームの後に Background 優先度で構築します。タブが選択された場合は即時に構築します。 | `faml:Defer="True"` (`Content` / `Child`) | `FAML_DEFER=0` |
| 並列事前 JIT: ウィンドウの生成コードをスレッド プールで JIT コンパイルします。 | 自動 (生成された `Main`) | `FAML_WARMUP=0` |

### 計測結果 (samples/Faml.TaskManager)

計測の条件と方法:
- 同じマークアップから作った FAML 版と XAML 版を比較しました。XAML 版は `Sync-XamlTwin.ps1` で機械的に生成し、`faml:` 属性は無視されます。
- .NET 11.0.0 と .NET Framework 4.8.1 で計測しました。CPU は AMD Ryzen 7 7735HS (16 論理プロセッサ) です。
- 各 20 回を交互に起動し、中央値を ms で示します。
- この環境のユーザー環境変数には `COMPLUS_ReadyToRun=0` が設定されていました。この設定はフレームワークの事前コンパイル済みコードを無効にし、最小の WPF アプリの起動を 0.63 秒から 2.2 秒に遅くします。計測ツールは子プロセスでこの設定を解除し、標準の条件で計測しました。

| 条件 | FAML 初回フレーム | XAML 初回フレーム | 差 | FAML UI 完成 | XAML UI 完成 |
| --- | ---: | ---: | ---: | ---: | ---: |
| .NET 11、JIT | 758.6 | 885.2 | **−126.7 (−14.3%)** | 826.1 | 916.0 |
| .NET 11、ReadyToRun | 740.0 | 856.5 | **−116.6 (−13.6%)** | 803.5 | 886.0 |
| .NET Framework 4.8.1 | 516.7 | 524.4 | −7.7 (−1.5%) | 567.9 | 558.4 |

- **改善の推移:** v1.3 の開発途中 (リソースを一括構築し、UI スレッドが待つ方式) は .NET 11 の JIT で −9.8%、ReadyToRun で −8.1% でした。リソースの遅延構築と、待たない先行構築によって、差を −14.3%、−13.6% に広げました。
- **App 初期化:** XAML より速くなりました (.NET 11: 23.2 ms 対 59.9 ms。従来は 76.6 ms で XAML より遅い状態でした)。
- **ウィンドウの構築と描画:** .NET 11 と .NET Framework の両方で、ウィンドウの構築は約 15%、表示から初回フレームまでは 7〜9% 短くなりました。
- **.NET Framework:** 差は小さく、UI 完成は 9.5 ms 遅れています。.NET Framework には階層型コンパイルがなく、生成コードがすべて最適化付きで JIT コンパイルされるため、その分が構築の短縮をほぼ相殺します。`FAML_WARMUP=0` と `FAML_ASYNC=0` はどちらも遅くなるため、現在の構成が最良です。
- **採用しなかった方法:** 次の 2 つは計測の結果、遅くなったため採用しませんでした。
  - 使用する型のクラス コンストラクターをバックグラウンドで先に実行する方法 (.NET Framework で +22 ms。スレッドの競合のため)。
  - App クラスの事前 JIT (.NET Framework で +95 ms)。
- **詳細:** `samples/Faml.TaskManager/README.md` と `samples/Faml.TaskManager/results/v1.3-final/` を参照してください。

### QuickLook プラグイン (QuickLook.Plugin.FAMLViewer)

QuickLook 4.5.0 以降で `.faml` を表示するプラグインを追加しました。表示する内容は次の 4 つで、ビューアーの UI 自体も FAML で書いています。

- 安全性を確認したうえでのプレビュー
- FAML 独自の構文を区別した色分け
- 変換後の XAML
- 情報

`tests/QuickLook.FAMLViewerChecks` (54 項目、すべて合格) は、QuickLook を起動せずに `IViewer` API で次の点を確認しています。

- リポジトリーのすべての `.faml` (19 ファイル) をプレビューできること。
- タスク マネージャーの `MainWindow.faml` に `App.faml` のリソースが適用されること。
- 悪意のあるドキュメントからは次のものが除去され、コードが実行されないこと。
  - `ObjectDataProvider` によるファイル書き込み
  - `x:Code`
  - イベント
  - `x:Static`
  - UNC パス
  - URI
  - 独自のアセンブリ
- 構文エラーのドキュメントでは、ソースとエラーを表示すること。

初版の不具合を次のように修正しました。

- `@@` が `@` にならず、そのまま表示されていました。
- `x:Class` の除外が、ウィンドウの代わりに使う `Border` のものとして報告されていました。
- 実際の QuickLook では、QuickLook 自身の暗黙のスタイルの影響で、プレビューのボタンが表示されていませんでした。

また、リテラル属性値の中に直接書いた改行を改行として保持するように、FAML の仕様を変更しました。対象はコンパイラー、ソースジェネレーター、変換、プレビューです。エラーの行番号は元の行のまま変わりません。この変更は `Faml.RuntimeChecks`、`Faml.CompilerChecks`、`QuickLook.FAMLViewerChecks` で検証しています。

## v1.2.0: .NET 10 対応と 3 種類の版 (2026-12-03)

FAML のツール (コンパイラー、ソースジェネレーター、x2fmigrate) と WPF ライブラリーを .NET 10 に対応させ、配布物を 3 種類の版に分けました。

| 版 | パッケージ | ライブラリー | ツール | VSIX |
| --- | --- | --- | --- | --- |
| N10 | `1.2.0-N10` | `net10.0-windows`、`net48`、`net481` | `net10.0` | 1.2.0.10 |
| N11 | `1.2.0-N11` | `net11.0-windows`、`net48`、`net481` | `net11.0` | 1.2.0.11 |
| NGlobal (共通版) | `1.2.0-NGlobal` | `net10.0-windows`、`net11.0-windows`、`net48`、`net481` | `net10.0` と `net11.0` (ビルドする SDK に合わせて自動選択) | 1.2.0.100 |

- **一元的な切り替え**: `Directory.Build.props` の `FamlDotNetVersion` (10 / 11 / Global) で、パッケージの内容、バージョン、テンプレートのターゲット フレームワーク、VSIX のバージョンが決まります。ソースツリーでは、コンパイラー、ソースジェネレーター、WPF ライブラリーを常に両方の .NET 向けにビルドします。NuGet の復元はプロジェクト参照ごとのプロパティを無視するため、復元するターゲット フレームワークを版に依存させない設計にしました (版ごとに変えると NETSDK1005 になることを x2fmigrate の検証で確認)。
- **NGlobal のツール選択**: パッケージ内の `WPFExtension.FAMLFramework.Variant.props` が、.NET 11 SDK では `tools/net11.0`、.NET 10 SDK と旧形式のプロジェクトでは `tools/net10.0` を選択します。テンプレート ウィザードは、.NET 11 SDK がインストールされていれば `net11.0-windows`、なければ `net10.0-windows` でプロジェクトを作成します。
- 単体のツール (`Faml.Compiler`、`x2fmigrate`) は `RollForward=Major` で、対象の .NET がなければ新しいメジャー バージョンで実行します。

| 検証 (2026-12-03) | N10 | N11 | NGlobal |
| --- | --- | --- | --- |
| `tests/run-all.ps1` のリポジトリ検証 14 項目 (Runtime、Compiler、XamlSyntax、WpfLiteral、CSharp73、ModernWpf、WebView2、NxConsole ×2、F#、Net48、Net481、x2fmigrate、診断) | すべて合格 | すべて合格 | すべて合格 |
| パッケージとテンプレート (`tests/Faml.PackageChecks`、global.json で SDK を 1 つに固定) | .NET 10 SDK + `net10.0-windows`: ソースジェネレーター、生成ファイル、VS MSBuild の 3 方式で合格 (ランタイム 10.0.15)。.NET 11 SDK + `net11.0-windows` でも合格 | .NET 11 SDK + `net11.0-windows`: 3 方式で合格 (ランタイム 11.0.0) | .NET 10 SDK + `net10.0-windows` (ツール `net10.0`) と .NET 11 SDK + `net11.0-windows` (ツール `net11.0`) で 3 方式すべて合格。.NET 11 SDK + `net10.0-windows` でも合格 |
| x2fmigrate の `net10.0-windows` プロジェクト | 移行とビルドに合格 | 拒否 (想定どおり) | 移行とビルドに合格 |

`deploy/v1.2.0-N10`、`deploy/v1.2.0-N11`、`deploy/v1.2.0-NGlobal` は `deploy/Build-Release.ps1` で生成し、パッケージ、VSIX、ツールの対象 .NET を確認しています。**実験用インスタンスでの確認 (2026-12-03)**

| 確認項目 | N10 (1.2.0.10) | N11 (1.2.0.11) | NGlobal (1.2.0.100) |
| --- | --- | --- | --- |
| テンプレートからの作成 | `net10.0-windows` / `1.2.0-N10` | `net11.0-windows` / `1.2.0-N11` | `net11.0-windows` (.NET 11 SDK があるため) / `1.2.0-NGlobal` |
| ビルド | エラー 0 | エラー 0 (ビルド、リビルドの後も `.faml` は FAML 構文のまま) | エラー 0 |
| プレビュー | デザイナーで表示 | デザイン画面のみ (XAML ペインを折りたたみ)。FAML ⇄ プレビューの双方向同期を確認 | デザイン画面のみ。双方向同期、IntelliSense (`Grid.Row` など)、ソリューションを開き直したときの復元を確認 |

双方向同期は、FAML の編集のプレビューへの反映と、生成 XAML の変更 (デザイナーでの変更に相当。自動化 API で編集) の FAML への書き戻しで確認しました。`FontSize` の変更と `{Binding Title, Mode=OneTime}` → `@!Binding(Title, Mode:OneTime)!` が FAML 構文を保ったまま反映されます。通常の `.xaml` (SDK 形式と従来形式) は、引き続き分割表示で開きます。

検証中に見つけて修正した不具合は次のとおりです。

- **ビルド後に `.faml` が XAML に置き換わる (重大)**: テンプレートの `.faml` は LF と CRLF が混在しており、デザイナーがプレビューの改行コードを CRLF に正規化すると、旧実装の逆同期 (先頭と末尾の一致だけで差分を求める方式) が文書全体を変更とみなし、`.faml` 全体を生成 XAML で置き換えていました (ビルド時の保存でディスクにも書き込まれる)。差分を行単位 (改行コードを無視した LCS) に変更し、改行コードだけの違いを変更として扱わないようにしました。さらに、文書の大半と複数の FAML 独自構文を書き換える変更や、変換し直してもデザイナーの XAML と一致しない結果は適用せず、FAML からプレビューを生成し直すようにしました。テンプレートの改行コードも CRLF に統一しました。
- **コード ペインへの FAML 表示 (`IVsTextView.SetBuffer`) の取り下げ**: ペインが空白になり、FAML 側のバッファーの言語サービスまで XAML に変わるため取り下げ、デザイナー自身の「ウィンドウを折りたたむ」機能で XAML ペインを折りたたむ方式にしました (レイアウトの記録はこのプレビューに限って無効化)。
- **開き直したプレビューのタブ**: ソリューションを開き直すと、プレビューのタブが通常のエディターで復元されていました。開き直してデザイナーで表示するようにしました。
## 主な成果

### 1. WPF コンパイラー

| バックエンド | 到達点 | 検証状況 |
| --- | --- | --- |
| WPF / C# | コントロール、名前、イベント、Binding、リソース、スタイル、トリガー、テンプレート (`FrameworkElementFactory`)、`StartupUri` | NxConsole 実コードで XAML 版と同一の検証に合格。`net10.0-windows`、`net11.0-windows`、`net48`、`net481` で確認 |
| WPF / F# | WPF ツリーと名前付き要素のレコードを生成するビルダー | 実行検証に合格 |

`.faml` は独自構文 (`@xmlns`、`@!Binding(...)!`、`@@`、`!(this.namespace)`) と、対応範囲の XAML 構文の両方を受け付けます。

### 2. ビルド統合

- **増分ソースジェネレーター (`Faml.Generator`)**: 版に対応する .NET SDK (N10 は .NET 10 以降、N11 は .NET 11 以降) のコマンドラインビルドでは Roslyn の増分ジェネレーターが C# を直接生成します。中間ファイルの入出力は発生しません。
- **生成ファイル方式へのフォールバック**: Visual Studio 内のビルド、デザイン時ビルド、.NET Framework 版 MSBuild では、`obj/.../faml/<backend>/*.g.cs` を生成します。ホストに応じて自動で切り替わり、`FamlUseSourceGenerator=false` で明示的に固定できます。
- **診断**: 構文エラーは `FAML001` として報告されます。ソースジェネレーターでは `.faml` の行と列が診断の位置になり、IDE から該当箇所へ直接移動できます。
- **パッケージ**: `WPFExtension.FAMLFramework` を、.NET 10 版 (`1.2.0-N10`: `net10.0-windows` / `net48` / `net481`)、.NET 11 版 (`1.2.0-N11`: `net11.0-windows` / `net48` / `net481`)、共通版 (`1.2.0-NGlobal`: 両方の .NET と `net48` / `net481`。ツールはビルドする SDK に合わせて自動選択) の 3 種類で配布します。

### 3. Visual Studio 2026 拡張機能 (FAML エディター、XAML プレビュー、IntelliSense、テンプレート)

`src/Faml.VisualStudio` の VSIX により、WPF の `.faml` を **FAML 構文のまま**編集できます。プレビューには Visual Studio の XAML デザイナー (`.xaml` と同じもの) をそのまま使用し、FAML から XAML への変換は内部でプレビュー専用に行います。

| 層 | 実装 |
| --- | --- |
| 変換と位置対応表 | `FamlXamlSyntax.Convert` が XAML と、FAML⇔XAML の文字位置の対応表を返す |
| FAML エディター | FAML コンテンツ タイプで開き、色分けと診断を行う。FAML 構文はエラーにしない。XML の誤りは変換後の XAML で検出し、FAML 上の位置に表示する |
| プレビュー | 変換した XAML を `obj\faml\preview\<パス>.xaml` に出力し、`FamlPreview` 項目 (非表示、コンパイル対象外) として XAML デザイナーで開く。編集から 0.4 秒後に反映 |
| 双方向の同期 | デザイナーは生成した XAML を表示し、コード ペインは `.faml` のバッファーを表示する。デザイナーでの変更は XAML の差分を位置対応表で FAML に写して適用する (実装済み、実験用インスタンスでの検証は未完了) |
| IntelliSense | 内蔵の WPF 補完 (WPF アセンブリのリフレクションによる要素名、プロパティ、イベント、添付プロパティ、`x:` ディレクティブ) を表示する |
| テンプレート | 「FAML WPF Application」。`@xmlns`、`!(this.namespace)`、`@!Binding(...)!` を使った FAML 構文 |

| 検証項目 | 結果 (VS 2026 18.12 の実験用インスタンス、2026-12-02) |
| --- | --- |
| WPF テンプレート → ビルド | エラー 0。`MainWindow.faml` は FAML 構文のまま「問題は見つかりませんでした」(エラー一覧も 0 件) |
| WPF プレビュー | 「MainWindow.faml [FAML preview]」として WPF XAML デザイナーに表示 (「Hello, FAML!」「Click me」) |
| 読み取り専用 (双方向化の前の版) | プレビューへの直接編集は拒否され (0x80041001)、内容は変わらない |
| 編集の同期 | FAML の編集 (`Hello, sync!`) がプレビューのファイルとデザイナーに反映 |
| IntelliSense | `<But` で Button など 8 候補、`<Button Grid.Ro` で `Grid.Row`／`Grid.RowSpan` などの補完一覧を表示 |

設計上の判断は次のとおりです。

- **XAML 言語サービスに `.faml` を直接渡さない**: 以前の版は `.faml` を XAML として開いていたため、FAML 構文が XAML のマークアップ エラーとして表示されていました。`.faml` は専用のエディターで扱い、XAML 言語サービスとデザイナーには変換後の XAML だけを渡す構成に変更しました。
- **IntelliSense の内蔵補完**: VS 2026 の XAML 言語サービスは、拡張機能が開いたプレビュー バッファーに対して補完を返しませんでした (問い合わせの経路は正常で、候補が 0 件)。このため、WPF の型情報から直接補完する方式にしました。
- **テンプレートと NuGet パッケージ**: パッケージは VSIX に同梱し、ウィザードが `%LOCALAPPDATA%\Faml\packages` に配置します。プロジェクトは `RestoreAdditionalProjectSources` で参照します (`nuget.config` は VS がプロジェクト フォルダーの設定を読まないため不採用。NU1101 で確認)。
- `tests/Faml.XamlSyntaxChecks` は、リポジトリとテンプレートの 13 ファイルで変換前後の生成コードの一致と位置対応表の往復を検証し、加えて IntelliSense の文脈判定と候補 (8 ケース)、デザイナー変更の FAML への書き戻し (7 ケース) を検証します。

### 4. サードパーティ コントロール対応 (ModernWpf、WebView2)

WPF バックエンドから NxConsole 固有の依存 (`GridNx` と `IsNC*` のプロパティ名) を取り除き、`NxCompiler`／`NxLiteral` を `WpfCompiler`／`WpfLiteral` に改名しました。代わりに、XAML と同じ汎用の規則を実装しています。

- `ISupportInitialize` の `BeginInit`／`EndInit`
- `ResourceDictionary` と `MergedDictionaries`
- 既知でない親への `IAddChild` による子要素の追加
- 名前と形によるイベントの判定
- 型が不明なリテラルの変換: C# コンパイラーがプロパティの型を確定し、`TypeConverter` で変換します。`Setter`／`Trigger` の `Value` は依存関係プロパティの型で変換します。

| 検証 | 内容 | 結果 |
| --- | --- | --- |
| ModernWpf | `ThemeResources`／`XamlControlsResources`、`WindowHelper.UseModernWindowStyle`、`SimpleStackPanel`、`ToggleSwitch`、`NumberBox`、`ControlHelper`、`AccentButtonStyle`、テーマ切り替えと DynamicResource、TwoWay Binding、イベント | 同一のマークアップの XAML 版と 25 項目すべてが一致 |
| WebView2 (HwndHost) | XAML で接続したイベント、`Source` (Uri)、`ZoomFactor`、`CreationProperties` (`ja-JP` がブラウザーに反映)、`NavigateToString`、WebMessage、`ExecuteScriptAsync`、`CapturePreviewAsync` による描画 | 合格 |
| WebView2CompositionControl | 上記と同じ項目に加え、WPF に渡された D3DImage のフレームの描画 | 合格 |

既存の NxConsole の検証は、特別扱いなしで引き続き合格します (`GridNx` は `IAddChild` で、`IsNC*` は依存関係プロパティの型で処理されます)。`WebView2CompositionControl` は Windows SDK の投影を使用するため、プロジェクトのターゲットを `net10.0-windows10.0.17763.0`／`net11.0-windows10.0.17763.0` 以降にする必要があります。これは WebView2 自体の要件です。

### 5. x2fmigrate (自動移行ツール)

既存の C# WPF プロジェクトを新しいディレクトリに複製します。複製先で XAML を FAML に変換し、ビルドが成功した場合にだけ結果を公開します。移行元は変更せず、既存の出力先も上書きしません。SDK 形式の `net11.0-windows` (N10 版のツールでは `net10.0-windows` も)、`net48`、`net481` に加えて、旧形式の .NET Framework 4.8／4.8.1 プロジェクトにも対応しました。ターゲットフレームワークは変更しません。

## 検証結果 (2026-12-01 実施、2026-12-02 に全項目を再実行)

| 検証 | 結果 |
| --- | --- |
| `Faml.RuntimeChecks` (WPF) | 合格 |
| `Faml.CompilerChecks` (診断) | 合格 |
| `Faml.FSharpBuilderChecks` | 合格 |
| `Faml.WpfLiteralChecks` (旧 `Faml.NxLiteralChecks`) | 合格 |
| `Faml.ModernWpfChecks` (ModernWpfUI 0.9.6) | 合格。同一のマークアップを FAML と XAML (BAML) でコンパイルし、25 項目の観測値がすべて一致 |
| `Faml.WebView2Checks` (WebView2 1.0.4314.35、ランタイム 158) | `WebView2` と `WebView2CompositionControl` の両方で合格 (初期化、Source、ZoomFactor、CreationProperties、ナビゲーション、WebMessage、スクリプト実行、描画) |
| `Faml.NxConsoleChecks` / `Faml.NxConsoleXamlChecks` (FAML と XAML の比較) | 両方合格 |
| `Faml.Net481Checks` (.NET Framework 4.8.1、`dotnet build`) | 合格 (ソースジェネレーター方式) |
| `Faml.Net481Checks` (.NET Framework 4.8.1、VS 2026 MSBuild 18.12.3) | クリーンからの再ビルドで警告 0、エラー 0。生成ファイル方式に自動で切り替わり、オブジェクト検証と起動検証 (`--startup`) の両方に合格 |
| `tests/x2fmigrate/check.ps1` | 合格 (旧形式 4.8.1 の移行は、vswhere が選択した VS 2026 MSBuild でビルド) |
| `Faml.XamlSyntaxChecks` (XAML への変換、位置対応表、テンプレート、IntelliSense の文脈判定、デザイナー変更の書き戻し) | 合格 (13 ファイル、生成コードが一致。補完 8 ケース、書き戻し 7 ケース) |
| `Faml.CompilerChecks` (XAML 形式の `{Binding}`、`d:` と、未知のマークアップ拡張の拒否) | 合格 |
| Visual Studio 拡張機能 (実験用インスタンス) | 上記「3」のとおり |
| `Faml.SourceGeneratorDiagnostics` | 意図どおりに失敗し、`FAML001` を `Invalid.faml(4,4)` に報告 |

### 性能 (小規模ツリー、1,000 インスタンス、ウィンドウ非表示)

| 実装 | 初回構築 | ウォーム構築 / インスタンス | アロケーション / インスタンス |
| --- | --- | --- | --- |
| FAML | 1,024.5 ms | **165.1 µs** | **4,200 B** |
| XAML (BAML) | 1,041.8 ms | 645.3 µs | 18,377 B |

ウォーム構築では約 3.9 倍速く、アロケーションは約 77% 少なくなりました。初回構築は WPF 自体の初期化が大半を占めるため、ほぼ同等です。これは単一の小規模ツリーで測定したローカルなマイクロベンチマークであり、一般的な性能を保証するものではありません。

## 制約と未解決事項

- 任意の XAML / AXAML との完全な互換性はありません。未対応の構文はビルドエラーになります。
- WPF のテンプレートは `FrameworkElementFactory` によるもので、XAML テンプレートの全機能は再現しません。
- WPF で XmlnsDefinition の URI (例: `http://schemas.modernwpf.com/2019`) には対応していません。`clr-namespace:` を使用してください。
- VS 拡張機能の内蔵の補完は WPF の標準アセンブリの型が対象です。サードパーティ コントロールの型は提示されません。
- x2fmigrate の出力は、このソースツリーを絶対パスで参照します。F#、マルチターゲット、WPF 以外のプラットフォームの移行は未対応です。
- `tests/x2fmigrate/legacy-nx-probe/` は、どのテストからも参照されていない調査用の複製です。リポジトリから除外することを推奨します。

## 今後の方針 (推奨順)

1. **ベースラインのコミット**: 現状はすべての検証に合格しています。この時点を初回コミットとして固定し、以後の差分を追跡できるようにすべきです。
2. **パッケージ参照による配布への移行**: x2fmigrate が絶対パスで参照している点は、実運用での最大の障害です。ローカル NuGet フィードからの `PackageReference` に置き換えれば、移行結果をそのまま持ち運べるようになります。
3. **WPF の互換範囲の拡大**: `{}` エスケープ、XmlnsDefinition の URI、`FrameworkElementFactory` で表現できないテンプレートなど、XAML との差を実アプリの移行で優先度付けして解消することが、実用化に最も効果があると考えます。
4. **CI の整備**: 上記の検証を一括で実行するスクリプトを用意し、各バックエンドの回帰を自動で検出できるようにするべきです。
