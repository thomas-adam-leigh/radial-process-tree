# radial-process-tree

A live wallpaper for **Windows** that draws every running process as a radial tree, refreshed
every few seconds. Each dot is a process, coloured by CPU usage (fill) and memory (border), with
"top 5 by CPU" and "top 5 by memory" tables in the corner. Every monitor gets its own image at
native resolution.

It is inspired by, and a port of, [pscircle](https://gitlab.com/mildlyparallel/pscircle) by
Ruslan Kuchumov, which does the same thing for Linux by reading `/proc` and painting the X11 root
window. This version replaces the Linux-specific parts with Win32 APIs and keeps the layout and
drawing code as a near line-for-line port, so it looks the same.

![screenshot](docs/screenshot.png)

It is a single C# executable. The only runtime requirement is the .NET 8 desktop runtime, which
Windows 10/11 machines usually already have. No WSL, no Python, no third-party packages.

## Download and run

You need a .NET SDK to build (version 8 or newer). Check with `dotnet --list-sdks`. If none is
listed, either `winget install Microsoft.DotNet.SDK.10` or, without admin rights:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\dotnet-install.ps1
& $env:TEMP\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:USERPROFILE\.dotnet"
```

Then, in PowerShell:

```powershell
git clone https://github.com/thomas-adam-leigh/radial-process-tree.git
cd radial-process-tree
powershell -ExecutionPolicy Bypass -File install.ps1
```

`install.ps1` builds the project, copies a single-file `PsCircle.exe` to
`%LOCALAPPDATA%\PsCircle\bin`, registers it to run at logon, and starts it. Your wallpaper
changes within a couple of seconds.

To try it without installing anything, build and render a PNG:

```powershell
dotnet build -c Release
.\bin\Release\net8.0-windows\PsCircle.exe --output tree.png --width 1920 --height 1080
```

## Running at startup

`install.ps1` already does this. To do it by hand, or after moving the exe:

```powershell
PsCircle.exe --install-startup
```

This creates `PsCircle.lnk` in your Startup folder pointing at `PsCircle.exe --daemon`. The
daemon is single-instance, so running it twice is harmless.

To stop and remove it:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
```

or `PsCircle.exe --uninstall-startup` and kill the `PsCircle` process. Windows keeps showing the
last image it rendered until you pick another wallpaper in Settings.

## Command line

```
PsCircle.exe                     render once and set the wallpaper on every monitor
PsCircle.exe --daemon            refresh every LoopDelay seconds (default 10)
PsCircle.exe --output out.png    write a PNG instead (add --width/--height)
PsCircle.exe --write-config      dump defaults to %LOCALAPPDATA%\PsCircle\pscircle.json
PsCircle.exe --theme <name>      copy themes\<name>.json over pscircle.json (see Themes)
PsCircle.exe --install-startup   / --uninstall-startup
PsCircle.exe --help
```

Log: `%LOCALAPPDATA%\PsCircle\pscircle.log`. Rendered images: `%LOCALAPPDATA%\PsCircle\out\`.

## Configuration

Run `--write-config`, then edit `%LOCALAPPDATA%\PsCircle\pscircle.json`. The running daemon
watches the file and redraws as soon as it is saved (a file that fails to parse is logged and
the last good config kept). Every key is optional: anything left out keeps its default. Every pscircle option is there under the same name (camel-cased): colours,
fonts, dot and link sizes, ring radii, sector angle, rotation, anchor process, top-list layout.
Sizes use pscircle's 3200x1800 reference units and are scaled by `Scale` (auto = monitor height /
1800), so one config works across monitors of different sizes.

Windows-specific additions and changed defaults:

| Option                  | Default                 | Notes                                                                 |
|-------------------------|-------------------------|-----------------------------------------------------------------------|
| `Background`            | `#000000`               | pscircle uses `#2a2a2a`                                               |
| `Dot.ColorMin`          | `#d97757`               | dot fill at idle; blends to `Dot.ColorMax` (red) as CPU rises         |
| `Link.ColorMin`         | `#817f79`               | link colour at low memory; pscircle uses `#3d5b63`                    |
| `Tree.FontColor`        | `#e5e4e1`               | also `Toplists.FontColor`; pscircle uses `#eeeeee` at 70% alpha       |
| `CollapseDuplicates`    | `true`                  | merges same-named leaf siblings into `N * name` (90 svchosts → one)   |
| `HideProcesses`         | `[]`                    | names whose subtrees are dropped, e.g. `["conhost"]`                  |
| `Tree.AnchorProcName`   | `services`              | the svchost hub sits at angle 0, like `kthreadd` upstream             |
| `Tree.RadiusIncrement`  | `[200,160,130,110,100]` | rings get tighter with depth; Windows trees are deeper                |
| `Toplists.Anchor`       | `top-right`             | list centres are relative to a corner (`center` = pscircle behaviour) |
| `BackgroundImage`       | none                    | PNG/JPG, `BackgroundImageMode` = `fill` or `tile`                     |

## Themes

`themes/` holds ready-made colour configs, installed by `install.ps1` to
`%LOCALAPPDATA%\PsCircle\themes`:

| Theme               | Look                                                              |
|---------------------|-------------------------------------------------------------------|
| `claudex-dark`      | the defaults: black, clay `#d97757` dots, warm grey links          |
| `claudex-light`     | warm ivory, deepened clay dots                                    |
| `elenjical-dark`    | elenjical.com's navy "terminal" theme, `#53bbf7` blue             |
| `elenjical-light`   | elenjical.com's "daylight" theme, navy text, `#0b6fa8` blue       |
| `elenjical-claudex` | Claudex near-black with the Elenjical blue                        |

`PsCircle.exe --theme elenjical-light` switches (it overwrites `pscircle.json`, so keep your own
tweaks in a theme file). Because the daemon watches the config, anything that copies a theme into
place switches the wallpaper within a second or two: for example a terminal's light/dark toggle.
The theme names match the author's WezTerm and herdr palette names for exactly that purpose.

## How it works

| pscircle (Linux)                          | radial-process-tree (Windows)                                     |
|-------------------------------------------|-------------------------------------------------------------------|
| reads `/proc/<pid>/stat`                  | Toolhelp32 snapshot + `GetProcessTimes` / `GetProcessMemoryInfo`  |
| sleeps `--interval`, samples again        | same: per-process CPU % = Δ(kernel+user) / elapsed / cores        |
| `/proc/stat`, `/proc/meminfo`             | `GetSystemTimes`, `GlobalMemoryStatusEx`                          |
| Buchheim tidy-tree layout (`node.c`)      | straight port (`src/Node.cs`)                                     |
| cairo → X11 root window or PNG            | GDI+ (`System.Drawing`) → one PNG per monitor                     |
| systemd user service                      | Startup-folder shortcut running `PsCircle.exe --daemon`           |
| n/a                                       | `IDesktopWallpaper` COM API sets a different image per monitor    |

Orphaned processes (parent already exited) and `System` hang off an invisible root, exactly like
pscircle's hidden PID 0. A parent/child link is only trusted if the parent started before the
child, which guards against PID reuse.

```
src/Node.cs               tidy-tree layout (port of node.c)
src/ProcessTree.cs        Windows process sampling, tree linking, stubs, top lists
src/Painter.cs            GDI+ drawing primitives (port of painter.c)
src/TreeVisualizer.cs     rings, dots, links, rotated labels (port of tree_visualizer.c)
src/ToplistVisualizer.cs  CPU / MEM tables (port of toplist_visualizer.c)
src/Wallpaper.cs          IDesktopWallpaper COM + SystemParametersInfo fallback
src/Config.cs             JSON config with pscircle's defaults
src/Program.cs            CLI, daemon loop, startup shortcut
```

## Licence

GPL-2.0, the same as pscircle, since the layout and rendering code derives from it.
