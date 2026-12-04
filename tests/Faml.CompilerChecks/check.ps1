# Command-line compiler checks (diagnostics, batch mode), with the net10.0 build of the compiler (the stand-alone tool's).
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$compiler = Join-Path $root "src\Faml.Compiler\bin\Release\net10.0\Faml.Compiler.dll"
dotnet build (Join-Path $root 'src\Faml.Compiler\Faml.Compiler.csproj') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Compiler build failed.' }
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('faml-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
# The checks below match the English messages; the language checks at the end choose the language themselves.
$savedLanguage = $env:FAML_LANGUAGE
$env:FAML_LANGUAGE = 'en'
try {
    $header = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="Test.MainWindow">'
    $cases = @(
        @{ Name = 'duplicate-content'; Markup = $header + '<Grid/><Grid/></Window>'; Expected = 'content' },
        @{ Name = 'invalid-binding'; Markup = $header + '<TextBlock Text="@!Binding(Title, Mode:Wrong)!"/></Window>'; Expected = 'Binding Mode' },
        @{ Name = 'unsupported-directive'; Markup = $header + '<Grid x:Key="key"/></Window>'; Expected = 'x:Key' }
    )
    foreach ($case in $cases) {
        $source = Join-Path $temp ($case.Name + '.faml')
        $output = Join-Path $temp ($case.Name + '.g.cs')
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or -not $message.Contains($case.Expected) -or (Test-Path $output)) {
            throw "Unexpected result for $($case.Name): $message"
        }
    }
    # XAML-compatible syntax used by the Visual Studio designer preview: {Binding} and mc:Ignorable/d: must compile
    # like the FAML forms (d: values are not emitted); unknown markup extensions are rejected.
    $designNs = 'xmlns:d="http://schemas.microsoft.com/expression/blend/2008" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d"'
    $xamlCases = @(
        @{ Backend = 'wpf'; Root = 'Window'; Expect = @('System.Windows.Data.Binding("Title")', 'BindingMode.OneWay') }
    )
    foreach ($case in $xamlCases) {
        $markup = "<$($case.Root) xmlns=`"http://schemas.microsoft.com/winfx/2006/xaml/presentation`" xmlns:x=`"http://schemas.microsoft.com/winfx/2006/xaml`" $designNs x:Class=`"Test.View`" d:DesignWidth=`"400`"><StackPanel><TextBlock Text=`"{Binding Title, Mode=OneWay}`" d:Text=`"design`"/></StackPanel></$($case.Root)>"
        $source = Join-Path $temp "$($case.Backend)-xaml.faml"; $output = Join-Path $temp "$($case.Backend)-xaml.g.cs"
        [System.IO.File]::WriteAllText($source, $markup)
        $message = (& dotnet $compiler --backend $case.Backend $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "XAML-compatible $($case.Backend) markup failed: $message" }
        $generated = [System.IO.File]::ReadAllText($output)
        foreach ($expected in $case.Expect) { if (-not $generated.Contains($expected)) { throw "$($case.Backend) output lacks '$expected'." } }
        if ($generated.Contains('design')) { throw "$($case.Backend) output contains design-time (d:) values." }

        $bad = "<$($case.Root) xmlns=`"http://schemas.microsoft.com/winfx/2006/xaml/presentation`" xmlns:x=`"http://schemas.microsoft.com/winfx/2006/xaml`" x:Class=`"Test.View`"><TextBlock Text=`"{Foo Key}`"/></$($case.Root)>"
        $source = Join-Path $temp "$($case.Backend)-bad.faml"; $output = Join-Path $temp "$($case.Backend)-bad.g.cs"
        [System.IO.File]::WriteAllText($source, $bad)
        $message = (& dotnet $compiler --backend $case.Backend $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or $message -notmatch 'markup extension') { throw "Unexpected result for $($case.Backend) {Foo}: $message" }
    }
    # v1.3.0: faml:Defer (deferred subtrees), faml:Async (background resources), parallel pre-JIT, RelativeSource, static literals.
    $faml = 'xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" xmlns:faml="urn:faml" mc:Ignorable="faml"'
    $v13 = @(
        @{ Name = 'defer'; Markup = "<Window $faml x:Class=`"Test.W`"><TabControl><TabItem Header=`"a`"><Grid/></TabItem><TabItem Header=`"b`"><Grid faml:Defer=`"True`"><TextBlock x:Name=`"Late`" Text=`"x`"/></Grid></TabItem></TabControl></Window>"; Expect = @('__famlDefer(', 'class __FamlDeferred', 'FAML_DEFER', 'this.Late = ') },
        @{ Name = 'warmup'; Markup = "<Application $faml x:Class=`"Test.App`"/>"; Expect = @('__famlWarmUp(); var app', 'PrepareMethod', 'FAML_WARMUP') },
        @{ Name = 'literals'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.InputBindings><KeyBinding Key=`"F5`"/></Window.InputBindings><DataGrid SelectionMode=`"Single`"><DataGrid.Columns><DataGridTextColumn Width=`"2*`" SortMemberPath=`"A`"/></DataGrid.Columns></DataGrid></Window>"; Expect = @('global::System.Windows.Input.Key.F5', 'DataGridSelectionMode.Single', 'DataGridLength(2d, global::System.Windows.Controls.DataGridLengthUnitType.Star)', 'SortMemberPath = "A"') },
        @{ Name = 'async-resources'; Markup = "<Application $faml x:Class=`"Test.App`"><Application.Resources><ResourceDictionary faml:Async=`"True`"><SolidColorBrush x:Key=`"b`" Color=`"#123456`"/><Style x:Key=`"s`" TargetType=`"Button`"><Setter Property=`"Background`" Value=`"{DynamicResource b}`"/></Style></ResourceDictionary></Application.Resources></Application>"; Expect = @('__famlStartResources(); __famlWarmUp(); var app', 'private static void __famlBuildResources()', '__famlOffer(0, ', '__famlOffer(1, ', 'new __FamlLazy(1, () =>', ')this).Resources = __faml', 'new __FamlResources()', 'style.Seal()', 'FAML_ASYNC') },
        @{ Name = 'linebreaks'; Markup = "<Window $faml x:Class=`"Test.W`"><StackPanel><TextBlock Text=`"a`r`nb`nc`" ToolTip=`"{Binding`r`n   Title}`" /></StackPanel></Window>"; Expect = @('Text = "a\nb\nc"', 'new global::System.Windows.Data.Binding("Title")') },
        @{ Name = 'relativesource'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.Resources><ControlTemplate x:Key=`"t`" TargetType=`"ComboBox`"><ToggleButton IsChecked=`"@!Binding(IsDropDownOpen, Mode:TwoWay, RelativeSource:TemplatedParent)!`"/></ControlTemplate></Window.Resources></Window>"; Expect = @('RelativeSource = global::System.Windows.Data.RelativeSource.TemplatedParent') }
    )
    foreach ($case in $v13) {
        $source = Join-Path $temp "v13-$($case.Name).faml"; $output = Join-Path $temp "v13-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "v1.3 case $($case.Name) failed: $message" }
        $generated = [System.IO.File]::ReadAllText($output)
        foreach ($expected in $case.Expect) { if (-not $generated.Contains($expected)) { throw "v1.3 case $($case.Name): output lacks '$expected'." } }
    }
    # v1.3.0 reflection-based compilation: everything is resolved from the WPF metadata (no per-type tables).
    $sys = 'xmlns:sys="clr-namespace:System;assembly=mscorlib"'
    $reflection = @(
        @{ Name = 'template-collections'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.Resources><ControlTemplate x:Key=`"t`" TargetType=`"Button`"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width=`"36`"/><ColumnDefinition/></Grid.ColumnDefinitions><Grid.Resources><SolidColorBrush x:Key=`"b`" Color=`"Red`"/></Grid.Resources><ContentPresenter Grid.Column=`"1`"/></Grid></ControlTemplate></Window.Resources></Window>"; Expect = @('SetValue(__famlInitProperty', '.ColumnDefinitions.Add(', 'RegisterAttached(', 'global::System.Windows.Controls.Grid.ColumnProperty, 1)') },
        @{ Name = 'lazy-resources'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.Resources><SolidColorBrush x:Key=`"b`" Color=`"Red`"/><Style x:Key=`"named`" TargetType=`"Button`"><Setter Property=`"Template`"><Setter.Value><ControlTemplate TargetType=`"Button`"><Border x:Name=`"Bd`"/></ControlTemplate></Setter.Value></Setter></Style><Border x:Key=`"eager`" x:Name=`"Kept`"/></Window.Resources></Window>"; Expect = @('.Resources = new __FamlResources();', 'Add("b", new __FamlLazy(() =>', 'Add("named", new __FamlLazy(() =>', 'OnGettingValue', 'this.Kept = ') ; Reject = @('Add("eager", new __FamlLazy') },
        @{ Name = 'text-content'; Markup = "<Window $faml $sys x:Class=`"Test.W`"><Window.Resources><sys:Double x:Key=`"size`">14</sys:Double><sys:String x:Key=`"text`">hello</sys:String></Window.Resources></Window>"; Expect = @('global::System.Double __faml', '= 14d;', '= "hello";') },
        @{ Name = 'animation'; Markup = "<Window $faml x:Class=`"Test.W`"><Border x:Name=`"B`"><Border.Triggers><EventTrigger RoutedEvent=`"Border.Loaded`"><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty=`"Opacity`" From=`"0`" To=`"1`" Duration=`"0:0:0.25`"/></Storyboard></BeginStoryboard></EventTrigger></Border.Triggers></Border></Window>"; Expect = @('global::System.Windows.FrameworkElement.LoadedEvent', 'new global::System.Windows.Duration(new global::System.TimeSpan(2500000L))', '.Children.Add(') },
        @{ Name = 'static-and-commands'; Markup = "<Window $faml x:Class=`"Test.W`"><StackPanel><Button Command=`"Copy`" Background=`"{x:Static SystemColors.ControlBrush}`"/><TextBlock FontSize=`"12pt`" Width=`"Auto`"/></StackPanel></Window>"; Expect = @('ApplicationCommands.Copy', 'global::System.Windows.SystemColors.ControlBrush', 'FontSize = 16d', 'Width = double.NaN') },
        @{ Name = 'no-runtime-conversion'; Markup = "<Window $faml x:Class=`"Test.W`"><Grid Margin=`"1,2`" Visibility=`"Hidden`"><Rectangle Fill=`"#80FF0000`" Stroke=`"Blue`" StrokeDashArray=`"2 1`"/></Grid></Window>"; Expect = @('new global::System.Windows.Thickness(1d, 2d, 1d, 2d)', 'Visibility.Hidden', 'DoubleCollectionConverter().ConvertFromInvariantString') ; Reject = @('TypeDescriptor', '__famlConvert') },
        # Review fixes: dictionaries loaded from Source stay plain and lazy dictionaries defer to WPF for BAML entries.
        @{ Name = 'source-dictionary'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceDictionary Source="Themes/Dark.xaml"/></ResourceDictionary.MergedDictionaries><SolidColorBrush x:Key="b" Color="Red"/></ResourceDictionary></Window.Resources></Window>'; Expect = @('new global::System.Windows.ResourceDictionary();', 'base.OnGettingValue', 'new __FamlResources()') },
        # Resource keys written as markup extensions; StaticResource reaches styles, templates and the theme.
        @{ Name = 'resource-keys'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.Resources><Style x:Key="s" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}"/><Style x:Key="r" TargetType="Border"><Style.Resources><SolidColorBrush x:Key="i" Color="Red"/></Style.Resources><Setter Property="Background" Value="{StaticResource ResourceKey=i}"/></Style></Window.Resources><Border Background="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"/></Window>'; Expect = @('__famlFindResource(typeof(global::System.Windows.Controls.Button)', '__famlFindResource("i"', 'SetResourceReference(global::System.Windows.Controls.Border.BackgroundProperty, global::System.Windows.SystemColors.HighlightBrushKey)', 'style.Resources', 'TryFindResource(key)') ; Reject = @('"{x:Type Button}"', '"ResourceKey=i"') },
        # Every Binding option, with nested markup, quotes and the {} escape.
        @{ Name = 'binding-options'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><TextBlock Text="{Binding Path=Price, StringFormat={}{0:N2}, FallbackValue=''n/a, none'', Delay=200, RelativeSource={RelativeSource AncestorType={x:Type Window}}}"/></Window>'; Expect = @('StringFormat = "{0:N2}"', 'FallbackValue = "n/a, none"', 'Delay = 200', 'RelativeSourceMode.FindAncestor) { AncestorType = typeof(global::System.Windows.Window) }') },
        # Condition with Binding keeps its Value; EventSetter binds the handler; SourceName resolves the trigger property.
        @{ Name = 'triggers'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.Resources><Style x:Key="s" TargetType="Button"><EventSetter Event="Click" Handler="OnClick"/><Style.Triggers><MultiDataTrigger><MultiDataTrigger.Conditions><Condition Binding="{Binding IsBusy}" Value="True"/></MultiDataTrigger.Conditions></MultiDataTrigger></Style.Triggers></Style><ControlTemplate x:Key="t" TargetType="Button"><Image x:Name="img"/><ControlTemplate.Triggers><Trigger SourceName="img" Property="Source" Value="{x:Null}"><Setter Property="Visibility" Value="Collapsed"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Window.Resources></Window>'; Expect = @('.Value = "True";', 'Handler = new global::System.Windows.RoutedEventHandler(this.OnClick)', 'global::System.Windows.Controls.Image.SourceProperty') },
        # An x:Name that hides an inherited member does not capture the root's own assignments.
        @{ Name = 'root-cast'; Markup = '<UserControl ' + $faml + ' x:Class="Test.U"><Grid x:Name="Content"/></UserControl>'; Expect = @('((global::System.Windows.Controls.UserControl)this).Content = ', 'this.Content = ') },
        # Literals as XAML reads them: enum converters before numbers, numeric font weights, line separators escaped.
        @{ Name = 'literals-2'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.InputBindings><KeyBinding Key="1" Command="Copy"/></Window.InputBindings><TextBlock FontWeight="700" Text="a&#x2028;b" xml:lang="ja-JP"/></Window>'; Expect = @('KeyConverter().ConvertFromInvariantString("1")', 'FontWeight.FromOpenTypeWeight(700)', 'a\u2028b', 'XmlLanguage.GetLanguage("ja-JP")') },
        # A template element's visual property value is created per instance (FrameworkElementFactory cannot share it).
        @{ Name = 'template-property-element'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.Resources><DataTemplate x:Key="d"><Button><Button.Content><TextBlock x:Name="t" Text="x"/></Button.Content></Button></DataTemplate></Window.Resources></Window>'; Expect = @('SetValue(__famlInitProperty', '.Content = ') ; Reject = @('this.t = ', 'RegisterName("t"') },
        # Text content whitespace, mc:Ignorable prefixes, and Name on a type without [RuntimeNameProperty].
        @{ Name = 'xaml-rules'; Markup = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" ' + $sys + ' xmlns:po="http://schemas.microsoft.com/winfx/2006/xaml/presentation/options" mc:Ignorable="po" x:Class="Test.W"><Window.Resources><sys:String x:Key="s">' + "`r`n      Hello   world`r`n    " + '</sys:String><SolidColorBrush x:Key="b" po:Freeze="True" Color="Red"/><DataGridTextColumn x:Key="c" Header="h"/></Window.Resources></Window>'; Expect = @('= "Hello world";') },
        # faml:Main="False": no generated Main (the project has its own).
        @{ Name = 'no-main'; Markup = '<Application ' + $faml + ' x:Class="Test.App" faml:Main="False"/>'; Expect = @('InitializeComponent()') ; Reject = @('static void Main(') }
    )
    foreach ($case in $reflection) {
        $source = Join-Path $temp "r-$($case.Name).faml"; $output = Join-Path $temp "r-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "Reflection case $($case.Name) failed: $message" }
        $generated = [System.IO.File]::ReadAllText($output)
        foreach ($expected in $case.Expect) { if (-not $generated.Contains($expected)) { throw "Reflection case $($case.Name): output lacks '$expected'." } }
        foreach ($rejected in @($case.Reject | Where-Object { $_ })) { if ($generated.Contains($rejected)) { throw "Reflection case $($case.Name): output contains '$rejected'." } }
    }
    $reflectionErrors = @(
        @{ Name = 'unknown-property'; Markup = "<Window $faml x:Class=`"Test.W`"><Grid Colour=`"Red`"/></Window>"; Expected = "has no property or event 'Colour'" },
        @{ Name = 'unknown-type'; Markup = "<Window $faml x:Class=`"Test.W`"><Gird/></Window>"; Expected = "Unknown WPF type 'Gird'" },
        @{ Name = 'invalid-enum'; Markup = "<Window $faml x:Class=`"Test.W`"><Grid Visibility=`"Gone`"/></Window>"; Expected = "'Gone'" },
        @{ Name = 'no-content'; Markup = "<Window $faml x:Class=`"Test.W`"><Image><Grid/></Image></Window>"; Expected = 'does not accept child content' },
        @{ Name = 'enum-range'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Grid Visibility="-1"/></Window>'; Expected = "'-1'" },
        @{ Name = 'empty-type'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Window.Resources><Style TargetType=""/></Window.Resources></Window>'; Expected = 'Invalid type' },
        @{ Name = 'keyword-name'; Markup = '<Window ' + $faml + ' x:Class="Test.W"><Grid x:Name="checked"/></Window>'; Expected = 'Invalid name' },
        @{ Name = 'diagnostic-position'; Markup = '<Window ' + $faml + ' x:Class="Test.W">' + "`r`n" + '  <Grid Colour="Red"/></Window>'; Expected = 'r-diagnostic-position.faml(2,' }
    )
    foreach ($case in $reflectionErrors) {
        $source = Join-Path $temp "r-$($case.Name).faml"; $output = Join-Path $temp "r-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or -not $message.Contains($case.Expected)) { throw "Unexpected result for $($case.Name): $message" }
    }
    $v13Errors = @(
        @{ Name = 'defer-template'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.Resources><DataTemplate x:Key=`"d`"><Border><Grid faml:Defer=`"True`"/></Border></DataTemplate></Window.Resources></Window>"; Expected = 'faml:Defer' },
        @{ Name = 'defer-panel'; Markup = "<Window $faml x:Class=`"Test.W`"><StackPanel><Grid faml:Defer=`"True`"/></StackPanel></Window>"; Expected = 'faml:Defer' },
        @{ Name = 'defer-value'; Markup = "<Window $faml x:Class=`"Test.W`"><Grid faml:Defer=`"Later`"/></Window>"; Expected = 'True or False' },
        @{ Name = 'linebreak-line-numbers'; Markup = "<Window $faml x:Class=`"Test.W`">`r`n<StackPanel><TextBlock Text=`"a`r`nb`r`nc`" />`r`n<Grid x:Key=`"k`" /></StackPanel></Window>"; Expected = '(5,' },
        @{ Name = 'async-window'; Markup = "<Window $faml x:Class=`"Test.W`"><Window.Resources><ResourceDictionary faml:Async=`"True`"/></Window.Resources></Window>"; Expected = 'Application.Resources' },
        @{ Name = 'async-name'; Markup = "<Application $faml x:Class=`"Test.App`"><Application.Resources><ResourceDictionary faml:Async=`"True`"><SolidColorBrush x:Key=`"b`" x:Name=`"B`"/></ResourceDictionary></Application.Resources></Application>"; Expected = 'x:Name' },
        @{ Name = 'unknown-directive'; Markup = "<Window $faml x:Class=`"Test.W`"><Grid faml:Lazy=`"True`"/></Window>"; Expected = 'Unknown FAML directive' }
    )
    foreach ($case in $v13Errors) {
        $source = Join-Path $temp "v13-$($case.Name).faml"; $output = Join-Path $temp "v13-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or -not $message.Contains($case.Expected)) { throw "Unexpected result for $($case.Name): $message" }
    }
    # v1.5.0: text content, x:ClassModifier / x:FieldModifier, faml:Startup (the XAML upgrade relies on them).
    $v15 = @(
        @{ Name = 'modifiers-text'; Markup = '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Class="Test.W" x:ClassModifier="internal"><StackPanel><TextBlock x:Name="T" x:FieldModifier="public">  Hi   there </TextBlock><Button>OK</Button><TextBlock>a <Bold>b</Bold> c</TextBlock></StackPanel></Window>'
           Expected = @('internal partial class W', 'public global::System.Windows.Controls.TextBlock T', '.Text = "Hi there";', '.Content = "OK";', 'Run("a ")', 'Run(" c")') },
        @{ Name = 'startup'; Markup = '<Application xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:faml="urn:faml" x:Class="Test.App" faml:Startup="Test.Views.Main"/>'
           Expected = @('new global::Test.Views.Main()', 'NavigationWindow') }
    )
    foreach ($case in $v15) {
        $source = Join-Path $temp "v15-$($case.Name).faml"; $output = Join-Path $temp "v15-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "$($case.Name) failed: $message" }
        $generated = [System.IO.File]::ReadAllText($output)
        foreach ($expected in $case.Expected) { if (-not $generated.Contains($expected)) { throw "$($case.Name): '$expected' missing in`n$generated" } }
    }
    $v15Errors = @(
        @{ Name = 'class-modifier'; Markup = $header.Replace('x:Class=', 'x:ClassModifier="private" x:Class=') + '</Window>'; Expected = 'x:ClassModifier' },
        @{ Name = 'mixed-text'; Markup = $header + '<StackPanel>a<Grid/></StackPanel></Window>'; Expected = 'inline content' }
    )
    foreach ($case in $v15Errors) {
        $source = Join-Path $temp "v15e-$($case.Name).faml"; $output = Join-Path $temp "v15e-$($case.Name).g.cs"
        [System.IO.File]::WriteAllText($source, $case.Markup)
        $message = (& dotnet $compiler --backend wpf $source $output 2>&1 | Out-String)
        if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or -not $message.Contains($case.Expected)) { throw "Unexpected result for $($case.Name): $message" }
    }

    # The .NET Framework 4.8 build of the compiler (FamlToolDotNetVersion=Framework) generates the same code as the .NET
    # build: every .faml of the repository, with the same reference assemblies (those of a .NET Framework 4.8.1 WPF app).
    $frameworkCompiler = Join-Path $root 'src\Faml.Compiler\bin\Release\net48\Faml.Compiler.exe'
    $probe = Join-Path $root 'tests\Faml.XamlUpgradeChecks\Faml.XamlUpgradeChecks.csproj'
    & dotnet restore $probe --nologo -v q | Out-Null
    $resolved = & dotnet msbuild $probe -nologo -t:ResolveReferences -p:TargetFramework=net481 -p:Configuration=Release -getItem:ReferencePath | Out-String
    if ($LASTEXITCODE -ne 0) { throw "Reference resolution failed: $resolved" }
    $references = Join-Path $temp 'references.txt'
    ($resolved | ConvertFrom-Json).Items.ReferencePath | ForEach-Object FullPath | Set-Content $references
    $famlFiles = @(git -C $root ls-files '*.faml' | Where-Object { $_ -notlike '*Invalid.faml' } | ForEach-Object { Join-Path $root $_ })
    foreach ($runtime in 'net', 'framework') {
        New-Item -ItemType Directory (Join-Path $temp $runtime) | Out-Null
        $famlFiles | ForEach-Object { "$_|$(Join-Path $temp "$runtime\$([IO.Path]::GetFileNameWithoutExtension($_))-$([Math]::Abs($_.GetHashCode())).g.cs")|" } | Set-Content (Join-Path $temp "$runtime.txt")
    }
    $netOut = & dotnet $compiler --backend wpf --references $references --assembly Probe --batch (Join-Path $temp 'net.txt') 2>&1 | Out-String
    $frameworkOut = & $frameworkCompiler --backend wpf --references $references --assembly Probe --batch (Join-Path $temp 'framework.txt') 2>&1 | Out-String
    if ($netOut -ne $frameworkOut) { throw "The .NET and .NET Framework compilers report differently:`n$netOut`n---`n$frameworkOut" }
    $compared = 0
    foreach ($file in Get-ChildItem (Join-Path $temp 'net') -File) {
        $other = Join-Path $temp "framework\$($file.Name)"
        if (-not (Test-Path $other) -or [IO.File]::ReadAllText($file.FullName) -ne [IO.File]::ReadAllText($other)) { throw "The .NET Framework compiler generated different code for $($file.Name)." }
        $compared++
    }
    if ($compared -lt 10) { throw "Only $compared .faml files compiled for the comparison:`n$netOut" }
    Write-Host "  .NET and .NET Framework compilers: identical output for $compared .faml files."

    # Languages: Japanese (the preferred language) and English, chosen by --language or FAML_LANGUAGE, written as UTF-8
    # when redirected; both compilers, also without --references (the installed WPF runtime / .NET Framework).
    $source = Join-Path $temp 'language.faml'
    [IO.File]::WriteAllText($source, $header + '<Grid Colour="Red"/></Window>')
    $savedEncoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    try {
        $languageCases = @(
            @{ Name = 'ja (--language)'; Language = $null; Arguments = @('--language', 'ja'); Expected = "'System.Windows.Controls.Grid' にプロパティまたはイベント 'Colour' がありません。" },
            @{ Name = 'en (--language)'; Language = $null; Arguments = @('--language', 'en'); Expected = "'System.Windows.Controls.Grid' has no property or event 'Colour'." },
            @{ Name = 'ja (FAML_LANGUAGE)'; Language = 'ja'; Arguments = @(); Expected = 'がありません。' },
            @{ Name = 'en (FAML_LANGUAGE)'; Language = 'en'; Arguments = @(); Expected = 'has no property or event' }
        )
        foreach ($case in $languageCases) {
            $env:FAML_LANGUAGE = $case.Language
            $tools = @(
                @{ Exe = 'dotnet'; Arguments = @($compiler); Name = '.NET' },
                @{ Exe = $frameworkCompiler; Arguments = @(); Name = '.NET Framework' }
            )
            foreach ($tool in $tools) {
                $arguments = @($tool.Arguments) + @($case.Arguments) + @($source, (Join-Path $temp 'language.g.cs'))
                $message = & $tool.Exe @arguments 2>&1 | Out-String
                if ($LASTEXITCODE -eq 0 -or $message -notmatch 'FAML001' -or -not $message.Contains($case.Expected)) { throw "Language check $($case.Name) failed with the $($tool.Name) compiler:`n$message" }
            }
        }
    } finally {
        [Console]::OutputEncoding = $savedEncoding
        $env:FAML_LANGUAGE = 'en'
    }
    Write-Host '  Japanese and English diagnostics (--language, FAML_LANGUAGE), .NET and .NET Framework compilers.'
    Write-Host 'FAML compiler diagnostic checks passed.'
} finally {
    $env:FAML_LANGUAGE = $savedLanguage
    Remove-Item -LiteralPath $temp -Recurse -Force
}
