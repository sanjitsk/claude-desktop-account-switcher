# How Claude Desktop Account Switcher works

Reference for people who want to know what `cprof` does to their computer, or who want to change it.

## The two programs

| Program | Kind | Job |
|---|---|---|
| `cprof.exe` | console | Every command: creates profiles, icons and shortcuts, manages the helper. |
| `cprof-helper.exe` | background, no window | Gives each profile's open windows their own taskbar button and icon. |

Both are built from the same source files in `src/`; `build.ps1` compiles them with a different entry point (`Cli` and `HelperMain`). They target .NET Framework 4.x, which is part of Windows 10 and 11, so there is nothing to install.

## Source map

| File | Owns |
|---|---|
| `Program.cs` | Argument parsing, one function per command, the menu. |
| `Store.cs` | Folder locations and `config.json` (the profile list). |
| `Profiles.cs` | Making a profile real: icon file, shortcuts, clearing window marks, folder size. |
| `ClaudeApp.cs` | Finding the installed Claude, the command a shortcut runs, which copies are running. |
| `IconMaker.cs` | Drawing the icon and writing the `.ico`. The colour palette. |
| `Shell.cs` | Windows shell calls: shortcuts, AppUserModelID on windows and shortcuts. |
| `Helper.cs` | The helper's hidden window and its shell hook. |
| `Service.cs` | The scheduled task that keeps the helper running. |

## Profiles

A profile is one entry in `config.json`:

```json
{
  "name": "Work",
  "slug": "work",
  "default": false,
  "dataDir": "C:\\Users\\you\\.claude-profiles\\profiles\\work",
  "color": "#2563EB",
  "letter": "W",
  "icon": "C:\\Users\\you\\.claude-profiles\\icons\\work-46cb1c353.ico",
  "customIcon": false,
  "appId": "ClaudeProfiles.Work",
  "desktop": true
}
```

`slug`, `dataDir` and `appId` are set when the profile is created and never change, so renaming a profile keeps its sign-in and its taskbar pin.

The **default** profile (`cprof add <name> --default`) has no data folder of its own. It is Claude's normal install, started the normal way, with a name and an icon attached. There can be one.

## Starting Claude on a profile

| Install | Default profile | Other profiles |
|---|---|---|
| Microsoft Store (MSIX) | `explorer.exe shell:AppsFolder\<package family>!Claude` | `%LOCALAPPDATA%\Microsoft\WindowsApps\claude-desktop.exe --user-data-dir="<folder>"` |
| Per-user installer | `%LOCALAPPDATA%\AnthropicClaude\claude.exe` | the same exe with `--user-data-dir="<folder>"` |

`claude-desktop.exe` is the *app execution alias* the Store package registers. Unlike the Start menu tile, it passes command-line switches to the app.

`cprof open` starts the profile's shortcut through Explorer, the same as a double-click, so environment variables set in your terminal do not reach the app.

The app allows one running copy per data folder. Starting a profile that is already running brings its window forward.

## Icons

Each icon is drawn at 256, 128, 64, 48, 32, 24 and 16 pixels and stored PNG-compressed in one `.ico`. Every change writes a new file name (`work-<hex>.ico`), because Windows caches icons by path and would keep showing the old picture. Shortcuts, taskbar pins and open windows are then pointed at the new file.

## Taskbar buttons

Windows decides which taskbar button a window belongs to, and which icon that button shows, from the window's *AppUserModelID*. All copies of Claude have the package's ID, so they share one button with the stock icon.

The helper sets four properties on each profile window (through `SHGetPropertyStoreForWindow`):

- `System.AppUserModel.ID` = the profile's `appId`
- `System.AppUserModel.RelaunchCommand` = the command that starts the profile
- `System.AppUserModel.RelaunchIconResource` = the profile's `.ico`
- `System.AppUserModel.RelaunchDisplayNameResource` = "Claude <name>"

The profile's shortcuts carry the same `appId`, so a shortcut pinned to the taskbar and the open window are one button.

These properties belong to the window and are gone when it closes. That is why a helper has to keep running.

### How the helper finds windows

1. It registers a shell hook (`RegisterShellHookWindow`). Windows then sends it a message when a taskbar window is created or activated.
2. For that window's process it checks the exe path (is it Claude Desktop?) and reads the command line once (which `--user-data-dir`?). The answer is cached per process.
3. It matches the data folder to a profile and sets the properties if they are not already right.

A scan of all Claude windows every 30 seconds is a safety net. A file watcher on `config.json` makes changes from `cprof` apply within a second; on such a change it also clears its mark from windows whose profile was removed.

It never reads anything from inside the app: only process paths, command lines and window properties.

### Keeping the helper running

`cprof` registers a per-user scheduled task, "Claude Profiles Helper", with two triggers: at sign-in, and every 10 minutes. The task is set to ignore a new start while one is running, so the second trigger only does something when the helper has stopped. It also runs on battery power.

A scheduled task is used, and not the Startup folder, because a program started by Task Scheduler does not belong to whatever started it. A helper started from inside a terminal or from Claude itself ends when that program does.

`cprof helper status` shows whether the task exists and whether the helper is running. The helper writes what it marked to `helper.log`.

## Environment variables

For testing and unusual setups:

| Variable | Effect |
|---|---|
| `CPROF_HOME` | Use this folder instead of `%USERPROFILE%\.claude-profiles`. |
| `CPROF_CLAUDE_EXE` | Full path of the Claude exe to start, when it is not found automatically. |
| `CPROF_DESKTOP_DIR`, `CPROF_STARTMENU_DIR` | Where shortcuts are written. |
| `CPROF_TASKBAR_DIR` | Where to look for shortcuts pinned to the taskbar. |
| `CPROF_NO_HELPER=1` | Never install, start or stop the helper. |

`test.ps1` uses all of them to run every command in a temporary folder without touching the real Desktop, Start menu, scheduled tasks or Claude.

## What was and was not tested

Tested on Windows 11 with the Microsoft Store version of Claude Desktop: creating and adopting profiles, both taskbar icons, a profile opened after the helper was running, icon changes on open windows, the helper being killed and restarted by its task.

Not tested: the per-user installer version of Claude, Windows 10, more than two profiles open at once, and how the app's updater behaves while several copies run.
