# X2CC (XAML to C# Converter)

[English](README.en.md) | 日本語

`x2cc` は WPF の XAML を C# に変換します。`x:Class` を持つ XAML (Window、UserControl、Page、Application など) から、同じオブジェクト ツリーを WPF の API で構築する partial クラス (`InitializeComponent`、`x:Name` のフィールド、Application の `Main`) を生成します。

- **WPF だけに依存:** 生成した C# は BAML を使わず、実行時に XAML を解析せず、FAML のライブラリーも必要としません。XAML の代わりにプロジェクトに追加すると、既存のコードビハインド (`InitializeComponent` の呼び出し、イベント ハンドラー) はそのまま動作します。
- **変換時の解決:** 型、プロパティ、イベント、内容プロパティ、型コンバーターによるリテラルの変換は、参照アセンブリのメタデータから変換時に解決します。プロジェクト自身の型は、生成した C# をコンパイルする C# コンパイラーが解決します。
- **FAML のコンパイラーを内部で使用:** 変換は FAML の XAML のフロント エンドと WPF のバックエンドで行います (`.faml` のファイルは作りません)。FAML が対応していない XAML の構文はエラー `X2CC001` として報告し、そのファイルの出力は作りません。

```powershell
dotnet build src/X2CC/X2CC.csproj -c Release
src/X2CC/bin/Release/net10.0/x2cc.exe MainWindow.xaml App.xaml --output Generated --assembly MyApp
src/X2CC/bin/Release/net10.0/x2cc.exe --project C:/path/MyApp.csproj --output C:/path/MyApp.x2cc
```

| オプション | 内容 |
| --- | --- |
| `--output <ディレクトリ>` | 出力先。ファイル単位の既定は XAML と同じフォルダー、プロジェクト単位の既定は `<プロジェクトのフォルダー>.x2cc` です。出力名は `<名前>.g.cs` (プロジェクト単位ではプロジェクト内のパスを保ちます)。 |
| `--reference <dll>`、`--references <一覧.txt>` | 型の解決に使う参照アセンブリ (既定: インストール済みの WPF)。 |
| `--assembly <名前>` | 相対的な画像やリソースの URI の基準 (`pack://application:,,,/<名前>;component/<フォルダー>/`)。 |
| `--no-main` | Application のルートに `Main` を生成しません (XAML で `ApplicationDefinition` 以外の Application と同じ)。 |
| `--project <.csproj>` | SDK 形式の C# プロジェクトの `Page` と `ApplicationDefinition` をすべて変換します。参照 (ビルドが解決するもの)、アセンブリ名、`StartupUri` はプロジェクトから決めます (`--configuration`、`--framework` で指定可能)。 |
| `--force` | X2CC が生成したものでない既存のファイルも上書きします (既定では上書きしません)。 |
| `--language ja\|en` | メッセージの言語。 |

**XAML の既定の扱い:** クラスは `public` (`x:ClassModifier` で変更)、`Main` は Application (プロジェクト単位では `ApplicationDefinition`) だけに生成します。Application の `StartupUri` は、変換したファイルのクラスを直接作成します。`x:Class` のない XAML (URI で読み込む ResourceDictionary など) は変換できません。ResourceDictionary をルートとするクラスは、`Source` (URI) では読み込めなくなるため `new` で作成してください。

**プロジェクトへの組み込み:** 生成したファイルをプロジェクトに追加し、元の XAML をプロジェクトから外します (SDK 形式では `<EnableDefaultPageItems>false</EnableDefaultPageItems>` と `<EnableDefaultApplicationDefinition>false</EnableDefaultApplicationDefinition>`、または該当する `Page` / `ApplicationDefinition` を `Remove`)。変換は XAML を変更するたびにやり直してください。XAML を残したまま C# に変える場合は、ビルド時の自動アップグレード (`WPFExtension.FAMLFramework` の参照) を使います。

**検証:** `tests/X2CC/check.ps1` が、ファイル単位とプロジェクト単位の変換、.NET 版と .NET Framework 版の出力の一致、既存のファイルの保護を確認し、TaskManager のサンプルの XAML 版を変換して、XAML を除いたプロジェクトを .NET と .NET Framework 4.8.1 でビルド・起動します (BAML が作られないこと、UI の表示が完了することを確認)。

**位置付け:** `.faml` と FAML のコンパイラー、x2fmigrate は引き続き拡張しますが、将来は XAML から C# への直接の変換 (X2CC) に移行する予定です。
