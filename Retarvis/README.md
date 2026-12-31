# Retarvis Search

A fork of [EverythingToolbar](https://github.com/srwi/EverythingToolbar) (MIT) that finds apps, Windows settings,
files and Retarvis chats in one window, and can ask Retarvis. It is a program of its own: it runs without Retarvis,
beside a normal EverythingToolbar, with its own settings (`%APPDATA%\Retarvis Search`).

Shortcut: Alt+Space. Pick another in Settings > Shortcuts, or in Retarvis's own settings: with Ctrl, Alt or Win, or a
single function, media or programmable key. If another program has it, search says which (PowerToys can be looked up),
keeps the setting and opens with Alt+Shift+Space until its next start.

Type `/` for filters: `z:` a drive, `.pdf` a type, `>100mb` a size, `/game`, `/app`, `/folder`, `/today` and more.
Steam and Epic games come from the libraries those programs list, with the covers Steam already keeps on disk.

## Installing

`Retarvis/package.sh <folder>` makes a zip and, with Inno Setup 6, `RetarvisSearchSetup_<version>.exe` (`setup.iss`).
The setup needs no administrator. It fetches the .NET 8 Desktop Runtime from Microsoft and Everything from voidtools
when they are missing, runs them only if their maker signed them, and Windows asks before they install.

## How it stays updatable

Our code is in `EverythingToolbar/Retarvis/` and this folder, which upstream doesn't have. Upstream's files carry only
these small edits, the only places an update can conflict:

| File | Edit |
| --- | --- |
| `EverythingToolbar/AppServices.cs` | `Hooks.AddRetarvis` puts our search and opener in front |
| `EverythingToolbar/SearchWindow.xaml.cs` | `Shell.Attach` rearranges the window |
| `EverythingToolbar/Services/ThemeService.cs` | `Look.Apply` adds our colours |
| `EverythingToolbar/Controls/SearchWindowAnimator.cs` | the window leaves an empty picture behind when it closes |
| `EverythingToolbar/Behaviors/SearchWindowPlacement.cs` | `Shell.Place` centres the window |
| `EverythingToolbar/EverythingToolbar.csproj` | our images and fonts |
| `EverythingToolbar.Launcher/EverythingToolbar.Launcher.csproj`, `Settings/TaskbarIntegration.xaml` | the program's name |
| `EverythingToolbar.App/Services/FilterProvider.cs` | `Named` brings back several remembered filters |
| `Services/GlobalShortcutListener.cs`, `Settings/Shortcuts.xaml` | `Shortcut.cs` decides what a taken key does; a new key is tried at once and Explorer is never closed for one |
| `Launcher`, `TrayIcon` | a left click on the tray icon opens and closes the window |
| `Launcher`, `Settings/TaskbarIntegration` | `--search <what>` from Explorer's menu; the switch for "Search with Retarvis" |
| `ConfigPaths` (also `RETARVIS_SEARCH_DATA`, another settings folder), `ToolbarLogger`, `SearchHistory`, `Launcher`, `TrayIcon`, `Utils`, `AutostartAdapter` | names of settings, log, startup entry |

To take the newest EverythingToolbar release, in Git Bash:

    Retarvis/update.sh

It merges the release, builds, runs `check.ps1` and restarts the app. On a conflict or a failed build it puts
everything back and says which files are in the way. `Retarvis/update.sh --build` only builds and restarts.

## Search with Retarvis on right-click

`RightClick.cs` writes the entry for a file, folder or drive into Explorer's menu each time the app starts: as the
first entry of Retarvis's own menu when that is installed (`context_menu.py` there writes the same), else by itself.
`MenuRow.cs` puts a "Retarvis" row under other programs' right-click menus while text is selected. Those can't be added
to from outside: Windows says when a menu opens, `MenuLines.cs` looks whether Copy can be picked in it, and the row
opens to Search, Ask, Summarize, Explain, Translate and Proofread. A click closes the menu, copies the text and puts
the clipboard back. Programs that draw their menus inside their own page (Discord, web apps) have none; Alt+R in
Retarvis works there.
The switch is in Settings, under the taskbar page.

## Talking to Retarvis

`RetarvisLink.cs` sends JSON over the local pipe `RetarvisIPC`; the other end is `retarvis/search_link.py` in
Retarvis. Set `RETARVIS_PIPE` to try it against another pipe.

Right-click on a chat hides or deletes it (`search_hide`, `search_delete`), when that Retarvis says it can. Hidden
chats come back from Retarvis's Conversations window.

`Service.cs` is the other direction: Retarvis (`retarvis/pc_search.py`) finds and opens things over the pipe
`RetarvisSearch` (`RETARVIS_SEARCH_PIPE`). It opens installed apps and documents, never a program file it only found.

`render.ps1` takes pictures of the real window off the screen, with settings of its own.

Fonts: SIL Open Font License, texts in `EverythingToolbar/Retarvis/Assets/Fonts/licenses`.
