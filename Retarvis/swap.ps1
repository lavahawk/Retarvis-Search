param($From,$To)
$From=(Resolve-Path $From).Path; $To=(Resolve-Path $To).Path
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win { delegate bool P(IntPtr h, IntPtr l);
[DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l); [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p); [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
public struct R { public int l,t,r,b; }
public static int Shown(uint pid) { int n=0; EnumWindows((h,l)=>{ uint p; GetWindowThreadProcessId(h,out p); R r; if(p==pid && IsWindowVisible(h) && GetWindowRect(h,out r) && r.r-r.l>300 && r.b-r.t>150 && r.l<20000) n++; return true; }, IntPtr.Zero); return n; } }
"@
$p=Get-Process RetarvisSearch | ? Path -eq "$To\RetarvisSearch.exe"
if (-not $p) { "not running from $To"; exit 1 }
$end=(Get-Date).AddSeconds(50)
while ([Win]::Shown($p.Id) -gt 0) { if ((Get-Date) -gt $end) { "Search is open: not swapped"; exit 1 }; Start-Sleep 1 }
Stop-Process -Id $p.Id -Force; $p.WaitForExit(); $t=Get-Date
robocopy $From $To /E /NFL /NDL /NJH /NJS /NP | Out-Null; "copy $LASTEXITCODE"
explorer.exe "$To\RetarvisSearch.exe"
Start-Sleep 4
$q=Get-Process RetarvisSearch; "running $($q.Id) since $($q.StartTime) responding $($q.Responding), closed for about $([int]($q.StartTime-$t).TotalSeconds) s"
"same build: $((Get-FileHash "$From\EverythingToolbar.dll").Hash -eq (Get-FileHash "$To\EverythingToolbar.dll").Hash)"
