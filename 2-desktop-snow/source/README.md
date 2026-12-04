# SnowDesk ❄

Snow falls on your Windows 11 desktop. It piles up in soft drifts on the top
edges of your windows and on the taskbar — even on maximized windows, where it
hangs over the top edge like a little cornice.

- **Grab a window and shake it** — its drift breaks loose and tumbles down.
- **Close a window** — its snow drops with it.
- **Move your cursor through the snow** — it carves a trail and kicks up powder.
- **Clicks pass straight through.** The snow never takes focus, never appears in
  Alt+Tab, and never gets in your way.
- A tiny **snowman** builds itself on the taskbar when the drifts get deep.
  Brush it with your cursor and it scatters. It will be back.
- Wind gusts come and go. Double-click the tray icon for a **blizzard**.
- Fullscreen games and videos pause the snow automatically.

## Run

```bat
SnowDesk.exe
```

Look for the snowflake in the system tray (it may be under the ^ overflow).
Right-click it for:

- **More snow**
- **Less snow**
- **Exit**

There is nothing to install. SnowDesk is a single .exe that uses the .NET
Framework 4.8 already included with Windows 11. It needs no network access and
runs as a single instance.

## Test

```bat
SnowDesk.exe --selftest
```

This creates real windows, checks that drifts accumulate and render, shakes a
window, closes a window, carves a cursor trail, clicks through the overlay,
checks focus behavior and tray commands, and writes `selftest.log`
(plus a few screenshots). It exits with code 0 only if everything passes.

## Build

```bat
build.bat
```

Uses the C# compiler that ships with .NET Framework 4.8, so no SDK is needed.