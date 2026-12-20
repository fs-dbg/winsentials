# winsentials

**fully open sourced, local and pretty much ZERO idle cpu**

winsentials is the reworked version of [love4wallpaper](https://github.com/fs-dbg/Love4wallpaper), rebuilt as a native C# (.NET 10) tray app for windows 10 and 11 (tested on windows 11).

the original was a single python file focused on one idea: hide the windows you aren't using so you can see your wallpaper. this keeps that idea exactly as it was, but turns it into a small framework of windows utilities. love4wallpaper is now just the first one, and more utilities can be added.

it's not branded or anything, no particular style. it's just for personal use because, again, windows sucks.

## utilities

every utility gets the same controls: a master switch, a global shortcut, a run button (only if it makes sense), and its own settings window to configure utility-specific options.

### Love4wallpaper

basically the same as the original, just rewritten in native C#.

#### foreground monitoring

feeds a 120ms debounce timer, so alt+tab overlays and taskbar flicker don't trigger anything. a winevent hook detects focus changes, so there's no polling.

#### ignored windows

start, alt+tab, taskbar and desktop never count as the app you switched to, so clicking them doesn't minimize anything.

#### owned windows

owned windows of the same app don't minimize their parents.

#### hung applications

hung apps can't freeze it or prevent focus from moving (uses `ShowWindowAsync`).

#### fullscreen detection

a window counts as fullscreen only if it covers its monitor and either has no caption (borderless, etc.) or matches the monitor rect exactly (f11 fullscreen).

normal maximized windows overshoot the monitor by their resize border and have a caption, so they still get minimized.

it's checked per-monitor (multi-monitor support), and the process is dpi-aware.

### CenterWindows

#### what it centers

the shortcut (default `ctrl+alt+c`) centers the window you're using.

the run button and tray entry center the topmost real app window, since clicking them makes winsentials or the taskbar the foreground.

it centers the visible frame, not the invisible resize border windows adds, inside the monitor's work area. the taskbar is respected, window size never changes, and multi-monitor and mixed dpi are supported.

#### what it leaves alone

desktop and shell windows, hidden windows, tool windows, minimized windows, not responding windows, fullscreen windows (optional), excluded programs, and windows with no title bar AND no resize frame (apps that position themselves).

maximized windows are left alone by default. there's a setting to restore them first and then center.

## what changed from the python version

- one process. the old tray process + ui process + localhost socket + token are gone.
- the master switch actually removes the hook and timer when off (python kept them installed and ignored events).
- "ignore own windows" also means switching to winsentials doesn't minimize the app you were in.
- love4wallpaper starts OFF in winsentials, since it's the only utility that does things on its own.
- startup is one app-wide "launch with windows" switch, still with stale path detection.

## install

1. build it or grab `winsentials.exe` from a published release and run it.
2. it opens a window and sits in the tray. closing the window keeps it running. right-click the tray icon to exit.
3. enable whichever utilities you want. click a shortcut box and press a combo to change it (backspace clears).
4. enable "launch with windows" to start it minimized on login.

arguments:

- `--minimized`: start in the tray only.
- `--debug`: enable verbose logging.

opening it twice just brings the first instance forward.

**requirements:** windows 10 or 11 (x64 or arm64). nothing else if you use a published build.

## readme

- windows completely BLOCKS a normal process from minimizing or moving admin windows (elevated processes). add them to the exclusion list OR run winsentials elevated. i recommend the latter.
- love4wallpaper never touches windows with no minimize button, INTENTIONALLY.
- settings and the log live in `%AppData%\winsentials` (`settings.json`, `utilities\<id>.json`, `winsentials.log`). a corrupted file is renamed to `.bad` and replaced with defaults
- there are no extra threads. everything runs on the ui thread off windows events (`WM_HOTKEY`, one winevent hook, one debounce timer).
- all errors go to `winsentials.log`.
- shortcuts need ctrl, alt or win plus a key. conflicts are reported and the old shortcut stays active if a change is rejected.
- also, one of the first project i tried writing proper comments on (instead of lackluster, confusing comments.)

## license

MIT, see [LICENSE](LICENSE). love4wallpaper is also MIT, see [NOTICE.md](NOTICE.md).
