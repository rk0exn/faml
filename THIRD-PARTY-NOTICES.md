# Third-party notices / サードパーティの通知

FAML は MIT ライセンス ([LICENSE](LICENSE)) で配布します。FAML の配布物には、次のサードパーティのコンポーネントが含まれます。いずれも MIT ライセンスです。

FAML is distributed under the MIT License ([LICENSE](LICENSE)). The FAML deliverables contain the following third-party components, all under the MIT License.

| Component | Version | License | Contained in |
| --- | --- | --- | --- |
| System.Reflection.MetadataLoadContext | 10.0.15 | MIT (.NET Foundation and Contributors) | NuGet package `tools/net10.0`, `tools/net11.0`, `tools/net48`; Tools (`net10.0`, `net48`) |
| System.Collections.Immutable, System.Reflection.Metadata, System.Text.Json, System.Text.Encodings.Web, System.IO.Pipelines, Microsoft.Bcl.AsyncInterfaces | 10.0.15 | MIT (.NET Foundation and Contributors) | NuGet package `tools/net48`; Tools (`net48`) |
| System.Memory 4.6.3, System.Buffers 4.6.1, System.Numerics.Vectors 4.6.1, System.Runtime.CompilerServices.Unsafe 6.1.2, System.Threading.Tasks.Extensions 4.6.3 | (as listed) | MIT (.NET Foundation and Contributors) | NuGet package `tools/net48`; Tools (`net48`) |
| PolySharp (generated polyfill attributes compiled into the .NET Framework 4.8 builds of `Faml.Compiler.exe`, `x2fmigrate.exe` and `x2cc.exe`) | 1.15.0 | MIT (Sergio Pedri) | NuGet package `tools/net48`; Tools (`net48`) |

The .NET libraries above are built from https://github.com/dotnet/dotnet (dotnet/runtime) and https://github.com/dotnet/maintenance-packages. The third-party notices of the .NET libraries (version 10.0.15, as shipped in their NuGet packages) are in [THIRD-PARTY-NOTICES.dotnet.txt](THIRD-PARTY-NOTICES.dotnet.txt).

上記の .NET ライブラリーが含むサードパーティのコードの通知 (各 NuGet パッケージ 10.0.15 に同梱のもの) は [THIRD-PARTY-NOTICES.dotnet.txt](THIRD-PARTY-NOTICES.dotnet.txt) にあります。

## Not redistributed / 再配布しないもの

The following are used only to build or test FAML, or are provided by the host application, and are not contained in any deliverable: the Visual Studio SDK (`Microsoft.VisualStudio.SDK`, `Microsoft.VSSDK.BuildTools` and their dependencies, under the Microsoft Visual Studio Add-ons and Extensions license and the licenses listed in their own notices), Roslyn (`Microsoft.CodeAnalysis.*`, loaded from the user's compiler), QuickLook (`QuickLook.Common`, GPL-3.0, provided by the installed QuickLook), and the packages of the tests and samples (ModernWpfUI, Microsoft.Web.WebView2). The Visual Studio extension references the Visual Studio assemblies that Visual Studio itself provides.

次のものは FAML のビルドやテストにだけ使うか、ホスト アプリケーションが提供するもので、配布物には含まれません: Visual Studio SDK (`Microsoft.VisualStudio.SDK`、`Microsoft.VSSDK.BuildTools` とその依存関係。Microsoft Visual Studio Add-ons and Extensions のライセンスと、それぞれの通知に記載のライセンス)、Roslyn (`Microsoft.CodeAnalysis.*`。利用者のコンパイラーから読み込まれます)、QuickLook (`QuickLook.Common`。GPL-3.0。インストール済みの QuickLook が提供します)、テストとサンプルのパッケージ (ModernWpfUI、Microsoft.Web.WebView2)。Visual Studio 拡張機能は、Visual Studio 自身が提供する Visual Studio のアセンブリを参照します。

---

## .NET libraries (dotnet/runtime, dotnet/maintenance-packages)

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## PolySharp (https://github.com/Sergio0694/PolySharp, 1.15.0)

```
MIT License

Copyright (c) 2022 Sergio Pedri

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
