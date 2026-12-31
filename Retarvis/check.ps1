# Checks the built search logic without opening a window. Run with PowerShell 7 (any .NET 8+ runtime).
param([Parameter(Mandatory)][string]$Bin)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$Bin = (Resolve-Path $Bin).Path
[AppDomain]::CurrentDomain.add_AssemblyResolve({ param($s, $e) $p = "$Bin\$(($e.Name -split ',')[0]).dll"; if (Test-Path $p) { [Reflection.Assembly]::LoadFrom($p) } })
[Reflection.Assembly]::LoadFrom("$Bin\EverythingToolbar.dll") | Out-Null
$script:bad = 0
function Same($what, $got, $want) { if ("$got" -cne "$want") { $script:bad++; Write-Output "FAIL $what`: got '$got', want '$want'" } }
$c = [EverythingToolbar.Retarvis.RetarvisClient]; $a = [EverythingToolbar.Retarvis.AppCatalog]; $r = [EverythingToolbar.Retarvis.RowView]

Same "mark word start" $c::Mark("WordPad", "word") "*Word*Pad"
Same "mark not inside" $c::Mark("Password", "word") "Password"
Same "mark two words" $c::Mark("Inno Setup Compiler", "com inno") "*Inno* Setup *Com*piler"
Same "mark overlapping" $c::Mark("Settings", "set settings") "*Settings*"
Same "mark drops stars" $c::Mark("a*b", "x") "ab"
Same "exact beats start" ($a::Score("Word", "word") -gt $a::Score("WordPad", "word")) $true
Same "start beats inside" ($a::Score("WordPad", "word") -gt $a::Score("Password", "word")) $true
Same "initials" ($a::Score("Visual Studio Code", "vsc") -gt 0) $true
Same "two letters inside" $a::Score("Password", "or") 0
Same "no match" $a::Score("Word", "excel") 0
Same "nothing typed" $a::Score("Word", " ") 0
Same "question mark" $c::LooksLikeAQuestion("weather?") $true
Same "question word" $c::LooksLikeAQuestion("how to boil") $true
Same "app name" $c::LooksLikeAQuestion("visual studio code") $false
Same "pseudo chat" $c::IsPseudo("retarvis:chat\1") $true
Same "pseudo app" $c::IsPseudo("shell:AppsFolder\x") $true
Same "file" $c::IsPseudo("C:\a.txt") $false
Same "short path" $r::ShortPath("C:\a\b\c\d") "$([char]0x2026)\c\d"
Same "whole path" $r::ShortPath("C:\a\b") "C:\a\b"
$now = [DateTime]::UtcNow
Same "minutes" $r::Ago($now.AddMinutes(-5), $now) "5m"
Same "days" $r::Ago($now.AddDays(-3), $now) "3d"
Same "type unmarked" $c::PlainType("a*cat*.*png*") "a*cat*.png"
Same "type unmarked across" $c::PlainType("*a.b*") "*a*.b"
Same "file type alone" $c::NamedSo("wine_data.csv", "cs") $false
Same "file name" $c::NamedSo("cs notes.csv", "cs") $true
Same "file with its type" $c::NamedSo("report.pdf", "report.pdf") $true

# "Search with Retarvis" on right-click
$m = [EverythingToolbar.Retarvis.RightClick]
Same "clicked folder" $m::Term($env:SystemRoot) "`"$env:SystemRoot\`" "
Same "clicked drive" $m::Term("$($env:SystemDrive)`"") "`"$env:SystemDrive\`" "
Same "clicked file" $m::Term("$env:SystemRoot\explorer.exe") "explorer"
Same "selected text" $m::Term("  two`r`n  lines ") "two lines"
Same "selected a lot" $m::Term("word " * 100).Length 199
$row = $c.Assembly.GetType("EverythingToolbar.Retarvis.MenuRow")
function At($l, $t, $r, $b, $x, $y, $sure) { $row.GetMethod("IsMenuAt").Invoke($null, @($l, $t, $r, $b, $x, $y, $sure)) }
Same "menu at the mouse" (At 439 418 684 703 434 420 $false) $true
Same "menu opened upwards" (At 439 100 684 418 434 420 $false) $true
Same "panel elsewhere" (At 439 418 684 703 900 100 $true) $false
$l = [EverythingToolbar.Retarvis.MenuLines]
foreach ($t in "Copy", "&Copy`tCtrl+C", "Copy Ctrl+C", "Kopieren") { Same "'$t' is copy" $l::IsCopy($t) $true }
foreach ($t in "Copy Link", "Copy image", "Paste Ctrl+V", "Copy Link to Highlight") { Same "'$t' isn't" $l::IsCopy($t) $false }
# Explorer's entries, in a place of their own: with Retarvis's menu, with an older one, switched off
$place = "Software\RetarvisCheck$PID"; $k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($place)
function Has($p) { $x = $k.OpenSubKey($p); [bool]$x }
try {
    $k.CreateSubKey('Directory\Background\shell\RetarvisSearch').Close()
    $m::Write($k, "C:\s.exe", $true)
    Same "entry by itself" "$(Has '*\shell\RetarvisSearch') $(Has 'Drive\shell\RetarvisSearch') $(Has 'Directory\Background\shell\RetarvisSearch')" "True True False"
    $menu = $k.CreateSubKey('*\shell\RetarvisMenu'); $menu.SetValue('RetarvisVersion', '2')
    $m::Write($k, "C:\s.exe", $true)
    Same "older menu left alone" "$(Has '*\shell\RetarvisSearch') $(Has '*\shell\RetarvisMenu\shell\00_search')" "True False"
    $menu.SetValue('RetarvisVersion', '3')
    $m::Write($k, "C:\s.exe", $true)
    Same "in Retarvis's menu" "$(Has '*\shell\RetarvisSearch') $(Has '*\shell\RetarvisMenu\shell\00_search')" "False True"
    Same "its command" $k.OpenSubKey('*\shell\RetarvisMenu\shell\00_search\command').GetValue('') '"C:\s.exe" --search "%1"'
    $m::Write($k, "C:\s.exe", $false)
    Same "switched off" "$(Has '*\shell\RetarvisMenu') $(Has '*\shell\RetarvisMenu\shell\00_search') $(Has 'Drive\shell\RetarvisSearch')" "True False False"
} finally { $k.Close(); [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($place, $false) }
Same "tooltip" (At 439 418 684 440 434 420 $false) $false

# The shortcut
$k = [EverythingToolbar.Retarvis.Shortcut]; $key = [Windows.Input.Key]; $mod = [Windows.Input.ModifierKeys]
Same "programmable key alone" $k::Refused($key::F13, $mod::None) $null
Same "media key alone" $k::Refused($key::LaunchApplication2, $mod::None) $null
Same "letter alone" $k::Refused($key::A, $mod::Shift) "Shift+A is needed for typing. Add Ctrl, Alt or Win."
Same "letter with Alt" $k::Refused($key::A, $mod::Alt) $null
Same "unknown key" ($k::Refused($key::None, $mod::Alt) -like "Windows doesn't recognise*") $true
Same "shortcut's name" $k::Name($key::Next, $mod::Control -bor $mod::Windows) "Ctrl+Win+Page Down"

# A Steam of two libraries, one on another drive, one that isn't there.
$steam = Join-Path ([IO.Path]::GetTempPath()) "retarvis-check-steam"; Remove-Item $steam -Recurse -Force -ErrorAction Ignore
New-Item -ItemType Directory -Force "$steam\steamapps", "$steam\other\steamapps" | Out-Null
$other = "$steam\other".Replace('\', '\\')
Set-Content "$steam\steamapps\libraryfolders.vdf" "`"0`" { `"path`" `"$($steam.Replace('\', '\\'))`" } `"1`" { `"path`" `"$other`" } `"2`" { `"path`" `"Q:\\gone`" }"
function Game($in, $id, $name, $state, $dir) { Set-Content "$in\steamapps\appmanifest_$id.acf" "`"AppState`" { `"appid`" `"$id`" `"name`" `"$name`" `"StateFlags`" `"$state`" `"installdir`" `"$dir`" `"LastPlayed`" `"0`" }" }
Game "$steam\other" 730 "Counter-Strike 2" 4 "Counter-Strike Global Offensive"
Game $steam 570 "Dota 2" 6 "dota 2 beta"
Game $steam 99 "Half Downloaded" 1026 "half"
Game $steam 228980 "Steamworks Common Redistributables" 4 "shared"
# Games added by hand, in the binary list Steam keeps for each account: one is hidden, one is gone from the disk.
function Added($i, $id, $name, $exe, $hidden) { "`0$i`0`u{2}appid`0$id" + "`u{1}AppName`0$name`0`u{1}Exe`0`"$exe`"`0`u{2}IsHidden`0$([char]$hidden)`0`0`0`0tags`0`u{8}`u{8}" }
New-Item -ItemType Directory -Force "$steam\userdata\1\config" | Out-Null
$here = (Get-Process -Id $PID).Path
$list = "`0shortcuts`0" + (Added 0 "AAA$([char]0xB0)" "My Game.exe - Shortcut" $here 0) + (Added 1 "BBB$([char]0xB0)" "Hidden" $here 1) + (Added 2 "CCC$([char]0xB0)" "Gone" "C:\gone\gone.exe" 0) + "`u{8}`u{8}"
[IO.File]::WriteAllBytes("$steam\userdata\1\config\shortcuts.vdf", [Text.Encoding]::Latin1.GetBytes($list))
$games = [EverythingToolbar.Retarvis.Games]::Steam($steam)
Same "steam games" (($games | Sort-Object Name | ForEach-Object Name) -join ',') "Counter-Strike 2,Dota 2,My Game"
$id = [BitConverter]::ToUInt32([byte[]](0x41, 0x41, 0x41, 0xB0), 0)
Same "added game's link" ($games | Where-Object Name -eq "My Game").Path "steam://rungameid/$(([uint64]$id -shl 32) -bor 0x02000000)"
$cs = $games | Where-Object Game -eq 730
Same "steam link" $cs.Path "steam://rungameid/730"
foreach ($t in "cs", "cs2", "cs 2", "csgo", "counter strike", "counterstrike", "counter-strike 2", "global offensive") { Same "'$t' finds it" ($a::Rank($cs, $t) -gt 0) $true }
Same "'word' doesn't" $a::Rank($cs, "word") 0
Same "no steam" ([EverythingToolbar.Retarvis.Games]::Steam("").Count) 0
Remove-Item $steam -Recurse -Force

Same "slip swapped" $a::IsSlip("counterstrike2", "countersrtike") $true
Same "slip still typing" $a::IsSlip("photoshop", "phtos") $true
Same "slip other word" $a::IsSlip("counterstrike2", "computer") $false

function Reads($typed, $text, $query, $list = "") { $n = [EverythingToolbar.Retarvis.Narrow]::Read($typed); Same "read '$typed'" "$($n.Text)|$($n.Query)|$($n.List)" "$text|$query|$list" }
Reads "report" "report" ""
Reads "z: .pdf report" "report" '"z:\" ext:pdf'
Reads "c: z: x" "x" '<"c:\"|"z:\">'
Reads "big >100mb" "big" "size:>100mb"
Reads "/week notes" "notes" "dm:last7days"
Reads "/zip .pdf x" "x" "<ext:pdf|ext:zip;7z;rar;tar;gz;xz;iso>"
Reads "/games port" "port" "" "/game"
Reads '"c: x"' '"c: x"' ""
Same "filter being typed" ([EverythingToolbar.Retarvis.Narrow]::Read("/vi").Typing) "/vi"
Same "a path is no filter" ([EverythingToolbar.Retarvis.Narrow]::Read("/usr").Typing) ""

$m = [EverythingToolbar.Retarvis.Mixed]
function Filter($name, $search) { $f = [EverythingToolbar.Core.Data.Filter]::new(); $f.GetType().GetProperty("Name").SetValue($f, $name); $f.GetType().GetProperty("Search").SetValue($f, $search); $f }
$list = [EverythingToolbar.Core.Data.Filter[]]@((Filter "All" ""), (Filter "Apps" $c::AppsFilter), (Filter "Docs" "ext:doc"), (Filter "Folder" "folder:"))
$two = $m::Toggle($list[3], $list[2], $list)
Same "two filters" "$($two.Name): $($two.Search)" "Docs + Folder: <ext:doc|folder:>"
Same "apps aren't Everything's" $m::Toggle($two, $list[1], $list).Search "<ext:doc|folder:>"
Same "one off again" $m::Toggle($two, $list[2], $list).Name "Folder"
Same "none left" $m::Toggle($list[2], $list[2], $list).Name "All"
Same "all clears" $m::Toggle($two, $list[0], $list).Name "All"
Same "by name" $m::Named("Docs + Folder", $list).Search $two.Search
Same "a name that is gone" $m::Named("Docs + Gone", $list) ""

$day = [DateTime]::new(2026, 12, 21, 9, 0, 0)
function Says($typed, $want) { $q = [EverythingToolbar.Retarvis.Quick]::Try($typed, $day); Same "quick '$typed'" $(if ($q) { $q.Item1 } else { "" }) $want }
Says "15% of 80" "12"
Says "2+2*3" "8"
Says "(1+2)^2" "9"
Says "5 km in miles" "3.11 mi"
Says "1/0" ""
Says "2024" ""
Says "7-zip" ""
Says "12-21-2026" ""
Says "counter strike 2" ""
if ($script:bad) { exit 1 }
Write-Output "All checks passed."
