# Pictures of the real search window, drawn far off the screen and never activated, with settings of its own.
#   render.ps1 -Bin <build folder> -Out <folder> -Shots 'cs ;; / ;; z: .pdf report ;; {Apps + Documents} notes'
# A shot may end in keys: 'cs>Right>Right'. Set RETARVIS_PIPE to a test pipe, or a name nobody has for no Retarvis.
param([Parameter(Mandatory)][string]$Bin, [Parameter(Mandatory)][string]$Out, [string]$Shots = '', [int]$Wait = 1500, [double]$Scale = 1.5)
$ErrorActionPreference = "Stop"
$Bin = (Resolve-Path $Bin).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
if (-not $env:RETARVIS_SEARCH_DATA) { $env:RETARVIS_SEARCH_DATA = "$Out\data" }
if (-not $env:RETARVIS_SEARCH_PIPE) { $env:RETARVIS_SEARCH_PIPE = "RetarvisSearch_$PID" }   # never the real one
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$env:PATH = "$Bin;$env:PATH"
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s, $e) $p = "$Bin\$(($e.Name -split ',')[0]).dll"; if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } })
$dll = [Reflection.Assembly]::LoadFrom("$Bin\EverythingToolbar.dll")
[Reflection.Assembly]::LoadFrom("$Bin\EverythingToolbar.App.dll") | Out-Null
$app = [Windows.Application]::new(); $app.ShutdownMode = 'OnExplicitShutdown'
$frame = {
    param([int]$ms)
    $f = [Windows.Threading.DispatcherFrame]::new()
    $t = [Windows.Threading.DispatcherTimer]::new(); $t.Interval = [TimeSpan]::FromMilliseconds($ms)
    $t.add_Tick({ $f.Continue = $false }.GetNewClosure()); $t.Start()
    [Windows.Threading.Dispatcher]::PushFrame($f); $t.Stop()
}
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())
[EverythingToolbar.AppServices]::Initialize()
$ioc = [CommunityToolkit.Mvvm.DependencyInjection.Ioc]::Default
$w = $ioc.GetService([EverythingToolbar.SearchWindow])
$state = $ioc.GetService([EverythingToolbar.App.Search.SearchState])
$ioc.GetService([EverythingToolbar.Services.SearchWindowController]).SetIconMode($true)   # with its own search box, as when opened by the shortcut
$w.WindowStartupLocation = 'Manual'; $w.Left = -30000; $w.Top = -30000; $w.Width = 856; $w.Height = 696
$w.ShowActivated = $false; $w.ShowInTaskbar = $false; $w.Topmost = $false
[Windows.Window].GetMethod('Show').Invoke($w, @())
$w.Content.Opacity = 1   # it waits for its opening, which isn't played here
& $frame 2500
$n = 0
foreach ($shot in $Shots -split ' ;; ') {
    $all = $ioc.GetService([EverythingToolbar.App.Services.FilterProvider]).Filters
    $state.Filter = $all[0]
    if ($shot -match '^\{(.+?)\} ?(.*)$') {
        $shot = $Matches[2]
        foreach ($name in $Matches[1] -split ' \+ ') { $state.Filter = [EverythingToolbar.Retarvis.Mixed]::Toggle($state.Filter, ($all | Where-Object Name -eq $name), $all) }
    }
    $parts = $shot -split '(?<=[^ >])>(?=[A-Z])'
    $state.SearchTerm = $parts[0]
    & $frame $Wait
    foreach ($k in $parts | Select-Object -Skip 1) {
        $source = [Windows.PresentationSource]::FromVisual($w)
        $e = [Windows.Input.KeyEventArgs]::new([Windows.Input.Keyboard]::PrimaryDevice, $source, 0, [Windows.Input.Key]$k)
        $e.RoutedEvent = [Windows.UIElement]::PreviewKeyDownEvent
        $w.FindName('SearchBox').FindName('TextBox').RaiseEvent($e)
        & $frame 300
    }
    $dpi = 96 * $Scale
    $b = [Windows.Media.Imaging.RenderTargetBitmap]::new([int]($w.ActualWidth * $Scale), [int]($w.ActualHeight * $Scale), $dpi, $dpi, [Windows.Media.PixelFormats]::Pbgra32)
    $b.Render($w)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
    $file = "$Out\$('{0:00}' -f $n++).png"; $fs = [IO.File]::Create($file); $png.Save($fs); $fs.Close()
    Write-Output "$file  '$shot'"
}
[Environment]::Exit(0)
