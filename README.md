# Claude Desktop Account Switcher

**Use more than one Claude Desktop account on Windows, and tell them apart at a glance.** Work and Personal side by side: each with its own sign-in, its own icon, and its own taskbar button. The command is `cprof`.

<p>
  <img src="assets/icon-work.png" width="72" alt="Blue icon with a W badge">
  <img src="assets/icon-personal.png" width="72" alt="Orange icon with a P badge">
  <img src="assets/icon-client.png" width="72" alt="Green icon with a C badge">
  <img src="assets/icon-two.png" width="72" alt="Purple icon with a 2 badge">
</p>

Claude Desktop has one sign-in. To use a second account you sign out and back in, and if you do run two copies they look identical and pile onto one taskbar button. `cprof` fixes both:

- **A profile per account.** Each one is the same installed Claude app, started on its own data folder, so it keeps its own sign-in and chats. Your normal Claude is not changed.
- **An icon per profile.** A coloured icon with a letter badge on the Desktop, in the Start menu and on the taskbar, including on the button of the open window.
- **Stays that way.** A tiny helper starts with Windows and keeps the taskbar icons in place across app restarts and reboots.

Works with the Microsoft Store (MSIX) version of Claude Desktop. No administrator rights, nothing to install first.

> Not affiliated with or endorsed by Anthropic. The icons are drawn by this tool; no Anthropic artwork is included.

## Install

In PowerShell:

```powershell
irm https://raw.githubusercontent.com/sanjitsk/claude-desktop-account-switcher/main/install.ps1 | iex
```

Or download `cprof-windows.zip` from [Releases](https://github.com/sanjitsk/claude-desktop-account-switcher/releases), unzip it anywhere, and run `cprof.exe`.

To update, run the install line again. Your profiles are kept.

## Use

### Give the Claude you already use a name and colour

```powershell
cprof add Personal --default --color orange
```

Nothing about that app changes except how it looks: it gets a "Claude Personal" shortcut and its own taskbar icon.

### Add a second account

```powershell
cprof add Work --color blue
cprof open Work
```

A new Claude window opens. Sign in there once with the other account; it stays signed in.

### See what you have

```powershell
cprof list
```

```
  #  Profile   Icon      Window  Data
  1  Personal  orange P  open    Claude's own (your normal app)
  2  Work      blue W    closed  C:\Users\you\.claude-profiles\profiles\work

Taskbar helper: running
```

### Prefer a menu?

Run `cprof` with nothing after it. It lists your profiles and lets you add, open, recolour, rename and remove them by pressing a letter.

### Everything else

```powershell
cprof open work                      # open a window, or bring it forward (name, start of name, or number)
cprof icon Work --color green        # change the colour
cprof icon Work --letter WK          # one or two characters on the badge (none: no badge)
cprof icon Work --icon my.ico        # use your own icon file
cprof rename Work Office             # rename; the sign-in and taskbar pin are kept
cprof remove Work                    # remove the profile, keep its data
cprof remove Work --delete-data      # remove it and delete its sign-in and chats
cprof list --size                    # add each profile's size on disk
cprof list --json                    # for scripts
cprof doctor                         # check that everything is set up
cprof repair                         # recreate icons and shortcuts, restart the helper
cprof uninstall                      # remove everything cprof added
```

Colours: `blue`, `orange`, `green`, `purple`, `red`, `teal`, `pink`, `yellow`, `gray`, `black`, or any hex value such as `#2563EB`.

`--yes` answers confirmation questions, for scripts.

## Tips

- **Pin them.** Right-click "Claude Work" in the Start menu and choose *Pin to taskbar*. The open window then sits on its own pinned icon.
- **Closing a window does not quit Claude.** It keeps running in the background. To quit a profile, use *File > Exit* in its window. `cprof list` shows which are open.
- **Already have a second data folder?** `cprof add Work --data-dir "C:\path\to\folder"` adopts it and it stays signed in. A folder that has files in it but is not a Claude data folder is refused.
- **A new profile is several hundred megabytes** once you use it, because each copy keeps its own cache and its own download of Claude Code for the Code tab.

## How it works

- A profile is a shortcut that starts Claude with `--user-data-dir="<folder>"`. That is a switch of the browser engine Claude Desktop is built on. The app keeps its sign-in in its data folder, so a different folder is a different sign-in.
- Windows groups taskbar buttons by a hidden *AppUserModelID*. Every copy of Claude has the same one, which is why they share a button and an icon. `cprof-helper.exe` gives each profile's windows their own ID and icon, and the shortcuts carry the same ID so pinned icons line up.
- The helper is event-driven: Windows tells it when a window appears or is switched to. It does nothing the rest of the time. A per-user scheduled task ("Claude Profiles Helper") starts it at sign-in and checks every 10 minutes that it is still running.

More detail is in [docs/how-it-works.md](docs/how-it-works.md).

## Where things are

| What | Where |
|---|---|
| Programs | `%USERPROFILE%\.claude-profiles\bin` |
| Profile list | `%USERPROFILE%\.claude-profiles\config.json` |
| Icons | `%USERPROFILE%\.claude-profiles\icons` |
| Profile data (sign-in, chats) | `%USERPROFILE%\.claude-profiles\profiles\<name>` |
| Helper log | `%USERPROFILE%\.claude-profiles\helper.log` |

Your normal Claude's data stays where Claude keeps it. `cprof` never reads, copies or deletes any sign-in.

## Limits

- **Windows 10 and 11 only.**
- **Developed and tested on the Microsoft Store (MSIX) version of Claude Desktop.** The per-user installer version (`%LOCALAPPDATA%\AnthropicClaude`) is detected and should work the same way, but has not been tested.
- **`--user-data-dir` is not documented by Anthropic for Claude Desktop.** A future version of the app could stop accepting it. `cprof doctor` is the first thing to run if something stops working after an update.
- **A newly opened window can show the normal Claude icon for a moment** before the helper marks it.
- **Sign-in links may open in your normal Claude** instead of the profile you started from, because every copy answers the same links. If that happens, sign in with a code in the profile's window instead.
- Without the helper running, shortcuts keep their icons but open windows share one taskbar button again.

## Uninstall

```powershell
cprof uninstall
```

This removes the shortcuts, the helper and its scheduled task, and `cprof` itself. Profile data is kept unless you add `--delete-data`. Your normal Claude is left exactly as it was.

## Build from source

Needs nothing installed; it uses the C# compiler that ships with Windows.

```powershell
git clone https://github.com/sanjitsk/claude-desktop-account-switcher
cd claude-desktop-account-switcher
.\build.ps1      # writes dist\cprof.exe and dist\cprof-helper.exe
.\test.ps1       # end-to-end tests in a throwaway folder
.\install.ps1    # install this build for your user
```

## Credits

The idea of starting Claude Desktop on a data folder per account comes from [claude-swap](https://github.com/realiti4/claude-swap) and its `cswap desktop` command, which is the tool to use if you want to switch Claude Code accounts. This project shares no code with it and covers the parts it leaves out on Windows: the Microsoft Store install, and separate icons and taskbar buttons.

## License

MIT
