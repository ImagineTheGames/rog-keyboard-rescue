# Keyboard Rescue Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A tray app plus SYSTEM scheduled tasks that reset the ASUS N-KEY
keyboard controller on demand: tray click or `KeyboardRescue.exe fix`, with no
UAC prompt and a 3-level escalation. Every freeze is logged.

**Architecture:** One WinExe, `KeyboardRescue.exe` (.NET Framework 4.8.1),
with modes `tray | fix | reset N | ensure | probe | diag | install | uninstall`.
Logic that can be tested without hardware (escalation, ID parsing, the reset
sequence against an `IPnp` fake, JSON logging) lives in `Core/`. Win32
P/Invoke lives in `Native/`. Device actions shell out to `pnputil.exe`, whose
exit codes aren't localised. Device queries use CfgMgr32.

**Tech Stack:** C#, SDK-style csproj targeting `net481`, WinForms
(NotifyIcon), xUnit, Task Scheduler COM, `pnputil`, GitHub Actions
(`windows-latest`, build and test).

**Spec:** `docs/superpowers/specs/2026-12-09-keyboard-rescue-design.md`

## Global Constraints

- Default hardware ID: `USB\VID_0B05&PID_19B6`. The override file is
  `devices.txt`, read **only** from `%ProgramFiles%\KeyboardRescue\`.
- Install dir: `%ProgramFiles%\KeyboardRescue`. System log:
  `%ProgramData%\KeyboardRescue\reset.jsonl`, which users can read. User log:
  `%LOCALAPPDATA%\KeyboardRescue\episodes.jsonl`.
- Task folder `\KeyboardRescue\`, tasks `Reset1`, `Reset2`, `Reset3`, `Ensure`
  (the last one also has a boot trigger). Principal SYSTEM, execution limit
  `PT2M`, `IgnoreNew`, run on battery.
- Task SDDL: `D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;AU)`. If a non-elevated run
  is refused, switch to `GRGX` and re-test.
- Escalation window 3 minutes. Status wait 10 s per step. Probe kill timeout
  3 s. Log rotation at 1 MB to `.1`.
- Named event `Local\KeyboardRescue.Fix`. Single-instance mutex
  `Local\KeyboardRescue.Tray`.
- Logs hold VID/PID/MI plus port number only. Instance suffixes are stripped.
  No key contents ever.
- Manifest `asInvoker`. `install` and `uninstall` self-relaunch with `runas`.
- Commits use `35975464+ImagineTheGames@users.noreply.github.com`, set in the
  repo-local config only.

## Review Focus

1. **No N-KEY device present** (other laptop or model): `reset`, `ensure` and
   `diag` report "not found" and exit non-zero without throwing. The tray says
   "N-KEY keyboard not found". Owned by Task 2.
2. **Disable succeeds but enable fails** (level 2): enable is retried 3 times,
   the result is logged as failed, and the `ensure` task re-enables at boot.
   Owned by Task 2.
3. **`pnputil` exits 3010** (reboot required): the result is
   `NeedsReboot=true` and the tray tells the user to reboot. It doesn't count
   as success. Owned by Task 2.
4. **Fix pressed again while a reset is in flight** (mouse double-press): the
   second press is ignored. Owned by Task 1 (policy) and Task 5 (wiring).
5. **Log folder missing or unwritable:** logging failures never break the fix
   path. Owned by Task 1.

---

### Task 1: Repo scaffold + pure core logic

**Files:**
- Create: `KeyboardRescue.sln`, `src/KeyboardRescue/KeyboardRescue.csproj`,
  `src/KeyboardRescue/app.manifest`, `.gitignore`, `LICENSE` (MIT)
- Create: `src/KeyboardRescue/Core/DeviceIds.cs`,
  `Core/EscalationPolicy.cs`, `Core/JsonLog.cs`, `Core/Paths.cs`
- Test: `tests/KeyboardRescue.Tests/KeyboardRescue.Tests.csproj`,
  `DeviceIdsTests.cs`, `EscalationPolicyTests.cs`, `JsonLogTests.cs`

**Interfaces (Produces):**
- `static class DeviceIds`:
  - `IReadOnlyList<string> Default`
  - `IReadOnlyList<string> Load(string installDir)`: returns the defaults
    plus valid override lines.
  - `bool TryParseVidPid(string devicePath, out ushort vid, out ushort pid)`
  - `bool IsNKey(string devicePath, IReadOnlyList<string> ids)`
  - `string Sanitize(string instanceId)`: returns enumerator\VID&PID[&MI].
  - `int? PortFromLocation(string locationInfo)`
- `enum FixDecision { Run, IgnoreInFlight, Exhausted }`
- `sealed class EscalationPolicy`, with
  `Decide(DateTime now, DateTime? lastResetAt, int lastLevel, DateTime? lastNkeyKeyAt, bool inFlight)`
  returning `(FixDecision Decision, int Level)`. Window: `TimeSpan.FromMinutes(3)`.
- `static class JsonLog`, with
  `void Append(string path, IDictionary<string, object> record, long maxBytes = 1_048_576)`.
  It never throws, and it adds `"t"` (ISO-8601 local with offset).
- `static class Paths`: `InstallDir`, `ProgramDataDir`, `SystemLog`,
  `UserLogDir`, `UserLog`, `TaskFolder = "\\KeyboardRescue"`.

- [ ] **Step 1: Write failing tests.**
  - `EscalationPolicyTests`:
    - `FirstPress_RunsLevel1`: no lastReset → (Run, 1).
    - `PressWithin3Min_NoKey_Escalates`: lastLevel 1 at now-60s, no key →
      (Run, 2), and lastLevel 2 → (Run, 3).
    - `AfterLevel3_Exhausted`: lastLevel 3 at now-60s, no key →
      (Exhausted, 3).
    - `KeyAfterReset_StartsOver`: key at lastReset+5s → (Run, 1).
    - `PressAfterWindow_StartsOver`: lastReset now-181s → (Run, 1).
    - `InFlight_Ignored`: → (IgnoreInFlight, 0).
  - `DeviceIdsTests`:
    - `ParsesRawInputPath`: `\\?\HID#VID_0B05&PID_19B6&MI_00&Col02#7&8bfce01&0&0001#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}`
      → (0x0B05, 0x19B6).
    - `IsNKey`: is false for `...VID_046D&PID_C53F...`.
    - `Sanitize`: `USB\VID_0B05&PID_19B6\5&274D72C6&0&3` →
      `USB\VID_0B05&PID_19B6`, and
      `HID\VID_0B05&PID_19B6&MI_00&COL02\7&8BFCE01&0&0001` →
      `HID\VID_0B05&PID_19B6&MI_00&COL02`.
    - `PortFromLocation`: `Port_#0003.Hub_#0001` → 3.
    - `Load`: ignores comments, blank lines and lines not matching
      `^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}$` (case-insensitive), and
      de-duplicates.
  - `JsonLogTests`:
    - `AppendsOneLinePerRecord`: 2 appends → 2 parseable lines, each with
      `"t"`.
    - `RotatesAtCap`: a 200-byte cap → `.1` exists and the main file is
      smaller than the cap.
    - `UnwritablePath_DoesNotThrow`: path `Z:\nope\x.jsonl` doesn't throw.
- [ ] **Step 2:** `dotnet test` → FAIL (types missing).
- [ ] **Step 3:** Implement the four Core files. JSON via
  `System.Web.Script.Serialization.JavaScriptSerializer`.
- [ ] **Step 4:** `dotnet test` → all PASS.
- [ ] **Step 5:**
  - `git init`, set the repo-local name and no-reply email, commit
    `chore: scaffold + core escalation/ids/log logic`.
  - `gh repo create ImagineTheGames/rog-keyboard-rescue --public --source . --push`.

### Task 2: PnP queries + reset engine + `reset`/`ensure`/`diag` modes

**Files:**
- Create: `Native/CfgMgr.cs` (P/Invoke: `CM_Locate_DevNodeW`,
  `CM_Get_DevNode_Status`, `CM_Get_Device_ID_ListW`,
  `CM_Get_DevNode_PropertyW` for `DEVPKEY_Device_LastArrivalDate`,
  `DEVPKEY_Device_LocationInfo`, `DEVPKEY_Device_HardwareIds`)
- Create: `Core/IPnp.cs`, `Core/WindowsPnp.cs`, `Core/ICommandRunner.cs`,
  `Core/ProcessCommandRunner.cs`, `Core/ResetEngine.cs`, `Program.cs` (mode
  dispatch)
- Test: `ResetEngineTests.cs` (FakePnp, FakeRunner)

**Interfaces (Produces):**
- `sealed class DeviceState`, with properties `InstanceId`, `Present`,
  `Disabled`, `ProblemCode`, `StatusOk`, `LastArrival` (`DateTime?`), `Port`
  (`int?`).
- `interface IPnp`:
  - `string FindParent(IReadOnlyList<string> hardwareIds)`: the first present
    or phantom USB devnode whose hardware IDs contain one of the given IDs, or
    null.
  - `DeviceState GetState(string instanceId)`
- `interface ICommandRunner`: `int Run(string exe, string args, out string output)`
- `sealed class ResetResult`, with properties `Level`, `Found`, `Success`,
  `NeedsReboot`, `ReEnumerated`, `Steps` (`List<string>`), `Before`, `After`,
  `ElapsedMs`, and `ToRecord()` returning `IDictionary<string, object>`
  (sanitised IDs only).
- `sealed class ResetEngine(IPnp pnp, ICommandRunner runner, Func<TimeSpan, bool> waitUntil = null)`:
  - `ResetResult Reset(int level, IReadOnlyList<string> ids)`
  - `ResetResult Ensure(IReadOnlyList<string> ids)`

The pnputil args are exact:
- level 1: `/restart-device "<id>"`
- level 2: `/disable-device "<id>"`, then `/enable-device "<id>"`
- level 3: `/remove-device "<id>"`, then `/scan-devices`
- ensure: `/enable-device` if disabled, `/scan-devices` if not present

- [ ] **Step 1: Write failing tests** with FakePnp (scripted states) and
  FakeRunner (records calls, scripted exit codes):
  - `Level1_RestartsParent_SuccessWhenStatusOk`
  - `Level2_EnableRetried3Times_WhenEnableFails`: enable exits 1 every time →
    3 enable calls, `Success=false`.
  - `Level2_EnableStillCalled_WhenDisableThrows`: the runner throws on
    disable, and enable is still called.
  - `Level3_RemoveThenScan`
  - `Exit3010_SetsNeedsReboot_NotSuccess`
  - `NotFound_NoCommandsRun`: `Found=false`, zero calls.
  - `StatusNeverOk_TimesOut_NotSuccess`
  - `ReEnumerated_TrueWhenLastArrivalChanges`
  - `Ensure_Disabled_Enables`, `Ensure_Missing_Scans`, `Ensure_Ok_NoOp`
- [ ] **Step 2:** `dotnet test` → FAIL.
- [ ] **Step 3:**
  - Implement the engine.
  - `waitUntil` defaults to polling `GetState` every 250 ms for up to 10 s.
  - Program modes:
    - `reset N`: requires admin, otherwise exits 5. It appends
      `ToRecord()` + `"mode":"reset"` to `Paths.SystemLog`, then exits 0 on
      success, 2 if not found, 3 on failure, 4 if reboot is needed.
    - `ensure`: does the same with `"mode":"ensure"`.
    - `diag`: `AttachConsole(-1)`, then prints the parent and children state.
- [ ] **Step 4:** `dotnet test` → PASS. Run the real `KeyboardRescue.exe diag`
  (non-elevated). It shows `USB\VID_0B05&PID_19B6`, Present, StatusOk, port 3
  and LastArrival.
- [ ] **Step 5:** Commit `feat: pnp state + reset engine with escalation levels`.

### Task 3: HID probe (`probe` mode)

**Files:** Create `Native/Hid.cs`, `Core/HidProbe.cs`.

**Interfaces (Produces):** `probe` writes a single JSON object to stdout:
`{"collections":[{"up":"FF31","u":"0079","open":"rw|zero|fail","attrs":true,"feature":"ok|fail|n/a","err":0}],"lampArray":"ok|fail|timeout|absent"}`.
It exits 0. The tray parses the output and kills the process after 3 s.

Probe behaviour:
- Enumerate HID interfaces whose path contains `vid_0b05&pid_19b6`.
- Open with `GENERIC_READ|GENERIC_WRITE`, falling back to zero access.
- Read `HidD_GetAttributes` and the `HidP_GetCaps` usage page and usage.
- For a collection with UsagePage `0x59`, find the feature value cap with
  usage `0x03` (LampCount), then call `HidD_GetFeature` with that ReportID.
  This is the only feature read.

- [ ] **Step 1:** Implement it. It's hardware-bound, so there's no unit test,
  but parse the output shape in a tiny test
  (`HidProbeResult.Parse(json)` round-trip).
- [ ] **Step 2:** Run `KeyboardRescue.exe probe` and check the JSON lists 10
  collections, with col02 (keyboard) and col07 (mouse) `open=zero` and
  `lampArray=ok`.
- [ ] **Step 3:** Commit `feat: read-only HID health probe`.

### Task 4: Installer (`install`/`uninstall`)

**Files:** Create `Setup/Installer.cs`, `Setup/TaskXml.cs`.

**Interfaces (Produces):**
- `Installer.Install(string sourceExe)` and `Installer.Uninstall()`. Both
  return an exit code and print progress to the attached console.
- `TaskXml.Build(string exePath, string args, bool bootTrigger)` returns the
  Task Scheduler 1.2 XML.

Install behaviour:
- If not admin, relaunch with `runas` and the same args, then wait for it.
- Kill the running tray (by mutex owner process name).
- Copy the exe to `Paths.InstallDir`.
- Create `Paths.ProgramDataDir` with ACL SYSTEM and Admins full,
  Authenticated Users read.
- Register the 4 tasks via `Schedule.Service` COM with
  `RegisterTask(path, xml, 6, "SYSTEM", null, 5, sddl)`.
- Set HKCU `...\Run\KeyboardRescue = "<InstallDir>\KeyboardRescue.exe" tray`.
- Run the `Ensure` task, then start the tray non-elevated, using
  `explorer.exe "<exe>"` to drop elevation.

Uninstall reverses all of that and keeps the logs.

- [ ] **Step 1:** Unit test `TaskXml.Build`. The XML contains `PT2M`,
  `S-1-5-18`, `IgnoreNew`, a `BootTrigger` only when asked, and the quoted
  exe path.
- [ ] **Step 2:** Implement it. Run `install` (one UAC prompt, which the user
  approves).
- [ ] **Step 3: Verify, from this non-elevated session:**
  - `schtasks /run /tn "\KeyboardRescue\Ensure"` → SUCCESS, and a new
    `"mode":"ensure"` line appears in `reset.jsonl`.
  - If access is denied, apply the GRGX fallback.
- [ ] **Step 4:** Commit `feat: installer with SYSTEM tasks runnable by user`.

### Task 5: Tray app + `fix` trigger

**Files:**
- Create: `Tray/TrayApp.cs` (ApplicationContext, NotifyIcon, icon drawn at
  runtime from the Segoe Fluent/MDL2 keyboard glyph `\uE765`, with a state
  colour)
- Create: `Tray/InputMonitor.cs` (hidden NativeWindow, raw input registration,
  `WM_INPUT_DEVICE_CHANGE` re-match)
- Create: `Tray/FixCoordinator.cs`, `Native/RawInput.cs`

**Interfaces:**
- `InputMonitor` has properties `LastNkeyKey`, `LastOtherKey`,
  `LastPointer`, `VendorReportsSinceNkeyKey` and an event `NkeyKeyArrived`.
- `FixCoordinator.RequestFix(string source)` returns void and is async. It
  does the following, in order:
  1. Ask `EscalationPolicy.Decide`.
  2. If ignored, return. If exhausted, show the balloon "Still dead after 3
     resets — use sleep/wake or reboot".
  3. Show the balloon "Resetting keyboard…" and play `SystemSounds.Asterisk`.
  4. Run `probe` as a child process (3 s kill timeout).
  5. Run `schtasks /run /tn \KeyboardRescue\Reset{level}`.
  6. Poll `reset.jsonl` for a record with `t` ≥ start, for up to 30 s.
  7. Append the episode record (input ages, vendor count, probe, level,
     reset result) to `Paths.UserLog`.
  8. Show the result balloon. On the next `NkeyKeyArrived`, log
     `"confirmed":true` with the seconds since the reset, and show the balloon
     "Keyboard confirmed working".
- `fix` mode: if the named event exists, set it and exit. Otherwise run
  `schtasks /run /tn \KeyboardRescue\Reset1` and exit.
- Tray start:
  - Take the single-instance mutex. If it's already held, exit quietly.
  - Run the Ensure task once.
  - Open a listener thread on the named event.
  - Left-click → `RequestFix("tray")`.
  - Menu: Fix keyboard now / Open log folder / Exit.

- [ ] **Step 1:** Implement it.
- [ ] **Step 2: Manual check, keyboard working:**
  - Tray click → level-1 balloons → typing confirms, and `episodes.jsonl` has
    `"confirmed":true`.
  - `KeyboardRescue.exe fix` with the tray running → same flow.
  - Two quick clicks → one reset.
  - A second press within 3 min without typing → level 2, with the user
    confirming by typing.
- [ ] **Step 3:** Commit `feat: tray app, raw-input monitor, fix trigger`.

### Task 6: Docs, CI, hardware verification, publish

**Files:** Create `README.md` and `.github/workflows/build.yml` (build plus
`dotnet test` on `windows-latest`).

- [ ] **Step 1:** Write the README:
  - symptoms and affected models
  - the evidence summary and research links
  - install and uninstall
  - the G HUB mouse-button mapping (command
    `"C:\Program Files\KeyboardRescue\KeyboardRescue.exe" fix`)
  - where logs go and what they contain
  - a disclaimer that it's not affiliated with ASUS
- [ ] **Step 2: Hardware check.**
  - Run levels 1, 2 and 3 once each via the tray, with the user typing a reply
    after each one.
  - Record whether level 1 re-enumerated (`ReEnumerated` in the log).
  - If it didn't, note it in the README and keep the order. Level 2 and 3
    still cover it.
- [ ] **Step 3:** Commit and push. Confirm the CI run is green.
