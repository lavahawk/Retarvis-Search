# Retarvis Search

A fork of [EverythingToolbar](https://github.com/srwi/EverythingToolbar) (MIT) that finds apps, Windows settings,
files and Retarvis chats in one window, and can ask Retarvis. It is a program of its own: it runs without Retarvis,
beside a normal EverythingToolbar, with its own settings (`%APPDATA%\Retarvis Search`).

Shortcut: Alt+Space (Settings > Shortcut).

## How it stays updatable

Our code is in `EverythingToolbar/Retarvis/` and this folder, which upstream doesn't have. Upstream's files carry only
these small edits, the only places an update can conflict:

| File | Edit |
| --- | --- |
| `EverythingToolbar/AppServices.cs` | `Hooks.AddRetarvis` puts our search and opener in front |
| `EverythingToolbar/SearchWindow.xaml.cs` | `Shell.Attach` rearranges the window |
| `EverythingToolbar/Services/ThemeService.cs` | `Look.Apply` adds our colours |
| `EverythingToolbar/Behaviors/SearchWindowPlacement.cs` | `Shell.Place` centres the window |
| `EverythingToolbar/EverythingToolbar.csproj` | our images and fonts |
| `EverythingToolbar.Launcher/EverythingToolbar.Launcher.csproj`, `Settings/TaskbarIntegration.xaml` | the program's name |
| `ConfigPaths`, `ToolbarLogger`, `SearchHistory`, `Launcher`, `TrayIcon`, `Utils`, `AutostartAdapter` | names of settings, log, startup entry |

To take the newest EverythingToolbar release, in Git Bash:

    Retarvis/update.sh

It merges the release, builds, runs `check.ps1` and restarts the app. On a conflict or a failed build it puts
everything back and says which files are in the way. `Retarvis/update.sh --build` only builds and restarts.

## Talking to Retarvis

`RetarvisLink.cs` sends JSON over the local pipe `RetarvisIPC`; the other end is `retarvis/search_link.py` in
Retarvis. Set `RETARVIS_PIPE` to try it against another pipe.

Fonts: SIL Open Font License, texts in `EverythingToolbar/Retarvis/Assets/Fonts/licenses`.
