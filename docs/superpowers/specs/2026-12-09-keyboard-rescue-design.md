# Keyboard Rescue — design

Date: 2026-12-09
Repo: `ImagineTheGames/rog-keyboard-rescue` (public)

## Intent

On the ASUS ROG Strix SCAR 18 (G834JYR, and related G814/G834 models) the
built-in keyboard randomly stops sending keys. The touchpad keeps working. The
only fixes owners have found are sleeping and waking the laptop several times,
Armoury Crate → Device → Refresh, or uninstalling the keyboard in Device
Manager. All of them re-initialise the keyboard's USB controller.

Keyboard Rescue does that re-initialisation on demand, in about 3 seconds,
without a UAC prompt. It's triggered by a click on a tray icon or a spare mouse
button. It also records what the keyboard was doing at each freeze, so a later
version can detect freezes and fix them with no click.

## Evidence the design rests on

- The keyboard is the ASUS "N-KEY Device", USB `0B05:19B6` (firmware rev
  `0309`). It sits on internal xHCI root-hub port 3 and uses only Microsoft
  inbox drivers (`usbccgp` → `HidUsb` → `kbdhid` → `kbdclass`), with no
  third-party filters.
- This PC had 11 freezes in 60 days, visible in the event log as bursts of
  power-button Modern Standby cycles 3–13 s apart. The latest was 2026-12-09
  17:54.
- In the 12/4 and 12/9 freezes the device never left PnP: its last arrival time
  is still the 11/20 boot. The device stays present but stops delivering key
  reports.
- After the 11/12 freeze, port 3 logged "Device Descriptor Request Failed",
  meaning the controller was in a bad state at the USB level.
- Forum reports say the top-row hotkeys and M4 sometimes keep working during a
  freeze, so the controller is alive and only its keyboard path is wedged.
- On Linux, the same model logs `usb 1-3: reset full-speed USB device`. The
  kernel resets the device and the keyboard recovers. Windows does not do this.
- BIOS 322 is already the latest for G834JYR, so there is no BIOS fix. ASUS
  staff have been collecting logs since 2025 and have published no fix.

## Goals

1. When the keyboard freezes, one action (tray click or mouse button) brings it
   back. No admin prompt, works while a game has focus.
2. If the first reset doesn't work, pressing Fix again uses a stronger one.
3. Every freeze is logged with enough detail to find a reliable auto-detect
   signal later.
4. Starts with Windows, needs no attention, uses negligible resources.
5. Public, readable source that other owners of affected models can use.

## Non-goals (v1)

- Fixing the firmware bug itself. Only ASUS can do that.
- Detecting freezes and fixing them automatically. That is v2, once logs show a
  signal that can't fire falsely.
- Changing power settings such as USB selective suspend. That is a separate
  experiment, done by hand.

## Anti-goals (failure even if it "works")

- Resetting the keyboard when nobody asked. v1 only ever acts on an explicit
  trigger.
- Leaving the keyboard **disabled**. Every disable step must be paired with a
  guaranteed re-enable and a status check.
- Giving a normal user process a way to make the SYSTEM-level part do
  anything other than "reset this one keyboard".
- Logging anything personal: no keystroke contents and no serial numbers. Only
  timings, device status and probe results.

## Approaches considered

- **A. Desktop shortcut** that runs `pnputil` elevated. Trivial, but it needs a
  UAC click every time, is useless mid-game and never learns. Rejected; its
  reset logic lives on inside B.
- **B. Tray app plus SYSTEM scheduled tasks** (chosen). The user-level tray app
  handles the UI, the trigger and the input-timing monitor. The tiny privileged
  part runs only as fixed scheduled tasks.
- **C. Auto-detect from day one.** No proven signal yet, so the risk of false
  resets is unacceptable. Deferred to v2.

## Design

One executable, `KeyboardRescue.exe`, C# on .NET Framework 4.8.1, which is
built into Windows 11 so there's no runtime to install. It has these modes:

| Mode | Runs as | What it does |
|------|---------|--------------|
| (none) / `tray` | user, at logon (HKCU Run) | Tray icon. Click → Fix. Menu: Fix keyboard, Open log, Exit. Raw-input monitor. |
| `fix` | user | Asks the running tray to fix (named event). If no tray is running, starts the level-1 task directly. This is what a mouse button launches. |
| `reset <1\|2\|3>` | SYSTEM (scheduled task) | Does one reset level on the N-KEY device, waits for status OK, and appends a result line to the system log. |
| `install` / `uninstall` | elevated (one UAC prompt) | Copies the exe to `C:\Program Files\KeyboardRescue`, registers or removes the three tasks, the Run entry and the log folder. |
| `diag` | user | Prints the current device and probe state, for testing. |

**Reset ladder.** There are three scheduled tasks, one per level, so the
privileged side takes no user-supplied input:

1. `pnputil /restart-device <N-KEY composite instance>`
2. `pnputil /disable-device` then `/enable-device`. Re-enable sits in a
   `finally` block with retries, and the step only counts as done when status
   is OK.
3. `pnputil /remove-device` then `/scan-devices` (the forum's "uninstall in
   Device Manager" fix).

The device is found at run time by hardware ID (default `USB\VID_0B05&PID_19B6`;
the list is configurable for other ROG models), never by a hard-coded instance
path. If a press of Fix comes within 3 minutes of the last reset and no N-KEY
keystroke has arrived since, the tray starts the next level up. After level 3,
it tells the user to fall back to sleep/wake.

The task security descriptors let Authenticated Users *run* the tasks (not edit
them), so the non-elevated tray can start them without a UAC prompt.

**Monitor and diagnostics.** These run in the tray, in user context:

- **Raw input** for keyboards and mice, plus the N-KEY vendor usage pages:
  - the last time a key arrived from the N-KEY keyboard and from other keyboards
  - the last time the touchpad or mouse moved
  - vendor or hotkey report activity since the last N-KEY key
  - Timestamps only, never which key.
- **At each Fix press, before resetting:**
  - PnP status and problem code of all N-KEY nodes
  - a read-only HID probe: open each N-KEY collection, read its attributes and
    try `HidD_GetFeature` on its feature report IDs, on a worker thread with a
    timeout, recording ok / fail / timeout
- **After each reset:** time to the first N-KEY keystroke. This is the
  automatic proof that the fix worked.

**Logs.**

- Tray log: JSON lines at `%LOCALAPPDATA%\KeyboardRescue\episodes.jsonl`.
- SYSTEM log: `C:\ProgramData\KeyboardRescue\reset.jsonl`, readable by users.
- Both are rotated with a size cap.

**Mouse-button trigger.** In Logitech G HUB, assign a spare button to
*System → Launch Application* with the command
`"C:\Program Files\KeyboardRescue\KeyboardRescue.exe" fix`. The README covers
this.

**Feedback.** The tray shows a notification balloon: "Resetting keyboard…",
then "Keyboard reset (level N). Type something to confirm.", then "Keyboard
confirmed working" once a key arrives.

## Testing on this PC

- **Safe tests:** each reset level runs once while the keyboard works. After
  each one, the device must come back OK and typing must work. The user
  confirms by typing.
- **Install and uninstall:** run both, then check the tasks, the Run entry and
  the files.
- **Trigger paths:** tray click, `fix` with and without the tray running, and
  escalation on a second press.
- **Real proof:** only the next real freeze can confirm that the reset clears
  it. The logs will show which level worked.

## Settled details (from the builder review; builder's calls)

- **Privileged-side input.** The hardware-ID list is compiled into the exe.
  An optional `devices.txt` override is read **only** from the install folder
  in Program Files, which only admins can write. `reset` ignores any other
  location. The tasks' action points at the Program Files copy, never at a
  user-writable path.
- **Target node.** All levels act on the USB **composite parent**
  (`USB\VID_0B05&PID_19B6\…`, not `MI_xx` or `HID\…` children). Removing the
  parent takes the children with it. Install-time testing checks whether level
  1 actually re-enumerates the device, by whether `LastArrivalDate` changes.
  If it doesn't, the level order is revisited before shipping. A root-hub port
  cycle is out of scope because that hub also carries other USB devices.
- **Never leave it disabled.** Each task has a 2-minute execution limit. An
  idempotent `ensure` step runs at boot (its own SYSTEM task) and at every tray
  start. It re-enables the N-KEY device if it's disabled and rescans if it's
  missing. If level 3's rescan doesn't bring the device back, the tray says so
  and suggests sleep/wake or a reboot.
- **Identifying N-KEY keystrokes.** Raw-input devices are matched by VID/PID
  parsed from the device name. The device list is re-matched on
  `WM_INPUT_DEVICE_CHANGE`, because paths change after a reset. Hotkey and
  vendor reports are logged but do **not** count as keystrokes for escalation.
  A keystroke from another keyboard doesn't count either.
- **IPC.** A session-local named event (`Local\KeyboardRescue.Fix`), so only
  the user's own session can signal it. If `fix` finds no tray running, it
  starts level 1 only and does no escalation or diagnostics.
- **Install elevation.** The exe is `asInvoker`. `install` and `uninstall`
  relaunch themselves with `runas`, which gives one UAC prompt. The Run entry
  goes in the installing user's HKCU. `uninstall` closes the tray, removes the
  tasks, the Run entry and the program files, and keeps the logs (the path is
  printed).
- **Log privacy.** Device identity is logged as VID/PID/MI plus the USB port
  number. Instance-ID suffixes are stripped. No serials and no key contents.
- **HID probe safety.** It runs only at a Fix press, immediately before a
  reset, so it can't make things worse for long. It runs in a short-lived child
  process (`KeyboardRescue.exe probe`) with a 3 s kill timeout, so a hung
  request can't stall the tray. It uses standard read-only reports (the
  LampArray attributes report) and the vendor collections' attributes and caps.
  It sends no vendor feature requests in v1. A config flag can turn it off.
- **Feedback.** A balloon notification plus a short system sound, because
  balloons can be hidden in fullscreen games.
- **Runtime confirmed.** .NET Framework 4.8.1 is present (release 534296).
- **Tests.** The escalation and state logic is a pure class, unit-tested with a
  fake command runner (xUnit, official NuGet packages). A GitHub Actions
  workflow does build and test only. Hardware behaviour is tested manually on
  this PC.
- **Output type.** `WinExe`, so a mouse-button launch shows no console. `diag`
  attaches to the parent console when there is one.

## Builder's calls (not decided with the user)

- Language and runtime: C# on .NET Framework 4.8.1, built with the installed
  .NET SDK. Reference assemblies come from NuGet (official Microsoft package).
- MIT license. The README states the project is not affiliated with ASUS.
- Install location, log paths, the 3-minute escalation window and a 10 s status
  timeout per step.
- Commits use the account's GitHub no-reply email if the local git email is
  personal.

## Changes after hardware testing (2026-12-09)

- **Apps can veto removal.** On the test PC, G-Helper holds the N-KEY vendor
  collection `MI_00&Col04` open and vetoes every query-remove (Kernel-PnP
  event 225). So `restart-device`, `disable-device` and `remove-device` all
  fail while it runs.
- **The port cycle works.** `IOCTL_USB_HUB_CYCLE_PORT` on the parent hub
  re-enumerates the keyboard in about 0.3 s, and nothing can veto it. It is
  now level 1, and it only counts if the device reconnects with a new
  `LastArrivalDate`.
- **Remove-device is dropped.** When `remove-device` is vetoed, it leaves the
  composite parent unregistered while its children stay live (event 420).
  Neither a rescan nor closing the veto holder restores it.
- **Disable is refused.** `disable-device` is refused for the built-in
  keyboard: `ERROR_NOT_DISABLEABLE`, and with `/force` it returns 3010 even
  with nothing vetoing.
- **Final ladder:**
  - L1: port cycle via the PnP parent, falling back to `restart-device`
  - L2: `restart-device`
  - L3: find the hub port by VID/PID with
    `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX`, cycle it, then rescan
- **Self-heal.** `ensure` uses the same hub search to heal a half-removed
  keyboard without a reboot (verified on the test PC).
- **Blocker reporting.** Every failed reset reports `blockedBy` (from event
  225), so the tray can name the app to close.
