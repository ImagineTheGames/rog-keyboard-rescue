# ROG Keyboard Rescue

A small Windows tray app that un-freezes the built-in keyboard on ASUS ROG
Strix SCAR 18 / G18 laptops with one click. You no longer have to put the
laptop to sleep and wake it, over and over, until the keys come back.

> Not affiliated with or endorsed by ASUS. "ROG" and "ASUS" are trademarks of
> ASUSTeK Computer Inc. They are used here only to say which hardware this is
> for.

## The problem

On the ROG Strix SCAR 18 (G834JY / G834JYR / G834JZR) and Strix G18 (G814),
the built-in keyboard sometimes stops sending keys, all of them at once. When
that happens:

- The touchpad and mouse keep working, and some top-row hotkeys may too.
- Windows still shows the keyboard as present and healthy.
- Owners have found three things that bring it back:
  - sleeping and waking the laptop, often several times
  - Armoury Crate → Device → **Refresh**
  - uninstalling the keyboard in Device Manager

  All three re-initialise the keyboard's USB controller.
- ASUS has no fix yet. On the G834JYR the latest BIOS (322) still has it.

### What's going on

The keyboard isn't a plain laptop keyboard. It's an ASUS USB controller called
the **"N-KEY Device"** (USB `0B05:19B6`), which is internally connected to USB
port 3. Windows talks to it with its own standard drivers. During a freeze the
device stays connected but stops sending key reports, which suggests the
controller's firmware has locked up.

On Linux, the same laptops log `usb 1-3: reset full-speed USB device`, and the
kernel's automatic reset recovers the keyboard. Windows has no such automatic
reset, so the keyboard stays dead until something re-initialises it. Keyboard
Rescue is that something, on demand.

## How it works

- A tray icon (keyboard glyph) runs when you sign in. Windows 11 hides new
  tray icons under the **^** arrow, so on first run Keyboard Rescue marks its
  icon "always visible". If you hide it yourself later, it leaves your choice
  alone. **Left-click it** when
  the keyboard dies, or bind a spare mouse button to it (see below).
- The reset runs as a fixed Windows scheduled task under SYSTEM, so there's
  **no admin prompt** when you use it. Your account can start those tasks but
  can't change them.
- If the keyboard is still dead, **press Fix again** within 3 minutes. Each
  press tries the next level:

| Level | What it does |
|-------|--------------|
| 1 | **USB port reset**: the keyboard's hub port is cycled, so the keyboard disconnects and reconnects like an unplug/replug. Windows treats it as a surprise removal, so no program can block it. It counts only if the keyboard actually reconnects; if not, it falls back to restarting the device. |
| 2 | Restart the keyboard's USB device (driver stop and start). |
| 3 | Ask every USB hub which port the keyboard is on, reset that port, then rescan for hardware. This works even when Windows' record of the keyboard is broken. |

On a G834JYR, levels 1 and 2 reconnect the keyboard in under a second.

Keyboard Rescue never *removes* the device. If another program blocks a
removal, Windows leaves it half-removed until you reboot. The port reset
already gives the full reconnect that "uninstall in Device Manager" gave
people.

- A balloon tells you what happened. As soon as you type on the built-in
  keyboard again, it confirms "Keyboard is working".
- A boot-time task and every tray start make sure the keyboard is never left
  disabled or half-removed. If it is, they re-enable it, or reset its port and
  rescan.

### If it says "GHelper.exe blocked the reset"

Level 2 asks Windows to stop the device, and Windows refuses while a program
holds it open. [G-Helper](https://github.com/seerge/g-helper) keeps one
of the keyboard's control channels open, so that level is blocked while it
runs. The port resets (levels 1 and 3) still work. If you get this message, close
G-Helper from its tray icon, then press Fix again.

Running G-Helper **and** Armoury Crate's services at the same time means two
programs are sending lighting and hotkey commands to the same keyboard
controller. On Linux, the equivalent tool (`asusd`) was linked to this exact
keyboard misbehaving. If your keyboard freezes often, try using only one of
the two.

## Install

Requires Windows 10/11 x64. .NET Framework 4.8.1 is built into Windows 11.

1. Build it, or take `KeyboardRescue.exe` from the latest
   [Actions run](../../actions) artifact:
   ```powershell
   dotnet build -c Release
   ```
2. Install. You'll get one admin prompt:
   ```powershell
   .\src\KeyboardRescue\bin\Release\net481\KeyboardRescue.exe install
   ```

Install does the following:

- copies the exe to `C:\Program Files\KeyboardRescue\`
- creates the tasks `\KeyboardRescue\Reset1`, `Reset2`, `Reset3` and `Ensure`
  (the last also runs at boot)
- adds a sign-in startup entry for the tray icon
- creates a log folder owned by Administrators that only SYSTEM and admins can
  write to. Anything already sitting at that path, such as a folder someone
  else created or a link elsewhere, is moved aside or unlinked first, and the
  SYSTEM tasks refuse to log into an untrusted folder.

To uninstall:
```powershell
& "C:\Program Files\KeyboardRescue\KeyboardRescue.exe" uninstall
```

## Fix from a mouse button (Logitech G HUB)

In G HUB, select your mouse, choose a spare button, and go to
**System → Launch Application**. Add this command:

```
"C:\Program Files\KeyboardRescue\KeyboardRescue.exe" fix
```

Other mouse software works the same way: launch that command. `fix` hands the
request to the tray, which handles escalation and messages. If the tray isn't
running, `fix` runs level 1 directly.

## Commands

| Command | Purpose |
|---------|---------|
| `KeyboardRescue.exe` / `tray` | the tray app |
| `fix` | ask for a fix (what a mouse button should run) |
| `diag` | print the keyboard's device tree and status |
| `probe` | read-only HID health check, as JSON |
| `reset 1\|2\|3`, `ensure` | run by the scheduled tasks as SYSTEM |
| `install`, `uninstall` | set up or remove everything |

## Logs and privacy

- `%LOCALAPPDATA%\KeyboardRescue\episodes.jsonl` records each Fix press:
  - how long ago the built-in keyboard and other keyboards were last used
    (timings only)
  - the Windows status of each of the keyboard's devices
  - the probe result
  - which reset ran and whether you typed again afterwards
- `C:\ProgramData\KeyboardRescue\reset.jsonl` is what the SYSTEM task did.

Key contents are never read: the app only looks at raw-input *headers* (which
device, not which key). The mouse isn't watched at all, so a high-polling
gaming mouse costs nothing. Device IDs are logged without their unique instance
suffix. Logs rotate at 1 MB.

Each Fix press also runs a read-only health check of the keyboard
controller's HID channels. It only reads the standard lighting-attributes
report. To turn it off, create an empty file named `noprobe` in
`%LOCALAPPDATA%\KeyboardRescue\`.

These logs are what will tell us which reset level actually clears a real
freeze, and whether a freeze can be detected automatically in a future
version.

## Other models

The default device is `USB\VID_0B05&PID_19B6`. To add another ROG N-KEY
keyboard, put its ID on a line in `C:\Program Files\KeyboardRescue\devices.txt`
(admin-only folder), for example `USB\VID_0B05&PID_1A30`. Run
`KeyboardRescue.exe diag` to check it's found.

## Background reading

- [ROG forum: G834JYR keyboard randomly stopped working](https://rog-forum.asus.com/t5/rog-strix-series/rog-strix-scar-18-g834jyr-xs97-keyboard-randomly-stopped-working/td-p/1023505)
- [ROG forum: keyboard stops working randomly, G18 (11 pages)](https://rog-forum.asus.com/t5/rog-strix-series/after-the-latest-bios-update-keyboard-stops-working-randomly-g18/td-p/994660)
- [Bazzite #2970: built-in keyboard issues on ROG Strix SCAR 18 (Linux)](https://github.com/ublue-os/bazzite/issues/2970)
- Design and plan: [`docs/superpowers/`](docs/superpowers/)

## License

MIT
