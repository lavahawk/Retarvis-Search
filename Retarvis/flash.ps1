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

Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Threading; using System.Diagnostics;
public static class Watch {
 [StructLayout(LayoutKind.Sequential)] public struct R { public int l,t,r,b; }
 [StructLayout(LayoutKind.Sequential)] struct BI { public int size,w,h; public short planes,bits; public int comp,img,x,y,used,imp; public int c; }
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
 [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BI bi, uint u, out IntPtr bits, IntPtr s, uint o);
 [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
 [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
 public static List<string> Lines = new(); static volatile bool on;
 public static Thread T;
 public static void Start(IntPtr h) { on = true; Lines.Clear(); T = new Thread(() => {
   var dc = CreateCompatibleDC(IntPtr.Zero); int W=2200,H=1200; var bi = new BI{size=40,w=W,h=-H,planes=1,bits=32}; IntPtr bits; var bm = CreateDIBSection(dc, ref bi, 0, out bits, IntPtr.Zero, 0); SelectObject(dc,bm);
   var sw = Stopwatch.StartNew(); string last="";
   while (on) { R r; GetWindowRect(h,out r); int cl; DwmGetWindowAttribute(h,14,out cl,4); bool vis=IsWindowVisible(h);
     for(int i=0;i<40;i++) Marshal.WriteInt32(bits, (300*W+400+i*7)*4, 0);
     PrintWindow(h,dc,2); long sum=0; int n=0;
     for(int i=0;i<40;i++){ uint v=(uint)Marshal.ReadInt32(bits,(60*W+300+i*7)*4); sum+= (v&255)+((v>>8)&255)+((v>>16)&255); n++; }
     long m=0; for(int y=200;y<620;y+=6) for(int x=90;x<600;x+=9){ uint v=(uint)Marshal.ReadInt32(bits,(y*W+x)*4); m+=(v&255)+((v>>8)&255)+((v>>16)&255);} string s=$"list={m/3990} visible={vis} cloaked={cl!=0} placed={(r.l<90000 && r.l>-40000)} ink={sum/n}";
     if(s!=last){ lock(Lines) Lines.Add($"{sw.ElapsedMilliseconds,5} ms  {s}"); last=s; }
     Thread.Sleep(1); } }); T.Start(); }
 public static void Stop() { on=false; T.Join(); }
}
"@
$ib=[AppDomain]::CurrentDomain.GetAssemblies() | ? { $_.GetName().Name -eq 'Microsoft.Xaml.Behaviors' }
$bs=[Microsoft.Xaml.Behaviors.Interaction]::GetBehaviors($w)
foreach($b in @($bs)) { if ($b.GetType().Name -eq 'SearchWindowPlacement') { $bs.Remove($b) | Out-Null; 'placement removed' } }
$edge=[EverythingToolbar.SearchWindow].GetMethod('AnimateShow').GetParameters()[4].ParameterType
$bottom=[Enum]::Parse($edge,'Bottom')
$w.add_Showing({ $w.AnimateShow(-30000,-30000,1334,697,$bottom) })
$w.add_Hiding({ $w.AnimateHide($bottom) })
$F=[Reflection.BindingFlags]'NonPublic,Instance,Public'
$show=[EverythingToolbar.SearchWindow].GetMethod('Show',$F,[Type[]]@([EverythingToolbar.ShowOptions])); $hide=[EverythingToolbar.SearchWindow].GetMethod('HideAnimated',$F)
$o=[EverythingToolbar.ShowOptions]::new($false,$true)
$show.Invoke($w,@($o)); & $frame 2500; $hide.Invoke($w,@()); & $frame 1200
$hw=[Windows.Interop.WindowInteropHelper]::new($w).Handle
$bad=0
foreach($k in 1..30){ [Watch]::Start($hw); & $frame 30; $show.Invoke($w,@($o)); & $frame 330; [Watch]::Stop(); $ink=@([Watch]::Lines | ? { $_ -match 'visible=True cloaked=False' } | % { [int]($_ -replace '.*ink=','') }); $flash=$false; for($i=1;$i -lt $ink.Count;$i++){ if($ink[$i] -lt $ink[$i-1]-1){$flash=$true} }; if($flash){$bad++; "flash in $k : $($ink -join ' ')"}; $hide.Invoke($w,@()); & $frame (120+($k%4)*180) }
"opened 30 times, flashes: $bad; last: $($ink -join ' ')"
[Environment]::Exit(0)
