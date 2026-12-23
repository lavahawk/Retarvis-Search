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
if ($script:bad) { exit 1 }
Write-Output "All checks passed."
