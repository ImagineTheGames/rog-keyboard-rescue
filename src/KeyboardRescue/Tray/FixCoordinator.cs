using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Media;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using KeyboardRescue.Core;

namespace KeyboardRescue.Tray
{
    /// <summary>One Fix press: pick a level, probe, run the SYSTEM task, wait for its answer, tell the user, log it.</summary>
    internal sealed class FixCoordinator
    {
        private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(30);
        private const int ProbeTimeoutMs = 3000;

        private readonly InputMonitor _monitor;
        private readonly Action<TrayState, string, string, ToolTipIcon> _notify;
        private readonly SynchronizationContext _ui;
        private readonly EscalationPolicy _policy = new EscalationPolicy();
        private readonly ICommandRunner _runner = new ProcessCommandRunner();

        private DateTime? _lastResetAt;
        private int _lastLevel;
        private bool _inFlight;
        private DateTime? _awaitingSince;
        private int _awaitingLevel;

        public FixCoordinator(InputMonitor monitor, Action<TrayState, string, string, ToolTipIcon> notify)
        {
            _monitor = monitor;
            _notify = notify;
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _monitor.NkeyKeyArrived += OnNkeyKey;
        }

        public void RequestFix(string source)
        {
            var now = DateTime.Now;
            var d = _policy.Decide(now, _lastResetAt, _lastLevel, _monitor.LastNkeyKey, _inFlight);
            if (d.Decision == FixDecision.IgnoreInFlight) return;

            var episode = Snapshot(source, now);
            if (d.Decision == FixDecision.Exhausted)
            {
                episode["exhausted"] = true;
                JsonLog.Append(Paths.UserLog, episode);
                _lastResetAt = null; // the next press starts again at level 1
                _lastLevel = 0;
                SystemSounds.Exclamation.Play();
                _notify(TrayState.Problem, "Keyboard still not responding",
                    "Three resets didn't bring it back. Put the laptop to sleep and wake it, or restart.", ToolTipIcon.Warning);
                return;
            }

            int level = d.Level;
            episode["level"] = level;
            _inFlight = true;
            _awaitingSince = null;
            SystemSounds.Asterisk.Play();
            _notify(TrayState.Working, "Resetting keyboard…",
                level == 1 ? "Hang on a few seconds." : "Trying a stronger reset (level " + level + " of 3).", ToolTipIcon.Info);

            Task.Run(() => DoReset(level)).ContinueWith(t =>
                _ui.Post(_ => Finish(episode, level, t.IsFaulted ? null : t.Result), null));
        }

        private sealed class Outcome
        {
            public HidProbeResult Probe;
            public int TaskExit;
            public IDictionary<string, object> Result;
        }

        private Outcome DoReset(int level)
        {
            var o = new Outcome { Probe = RunProbe() };
            var since = DateTimeOffset.Now;
            string ignored;
            o.TaskExit = _runner.Run(Paths.SchtasksExe, "/run /tn \"" + Paths.TaskPath("Reset" + level) + "\"", out ignored);
            if (o.TaskExit != 0) return o;

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < AnswerTimeout)
            {
                o.Result = SystemLogReader.FindResult(SystemLogReader.ReadLines(Paths.SystemLog), since, "reset");
                if (o.Result != null) break;
                Thread.Sleep(300);
            }
            return o;
        }

        private void Finish(Dictionary<string, object> episode, int level, Outcome o)
        {
            _inFlight = false;
            _lastResetAt = DateTime.Now;
            _lastLevel = level;

            episode["probe"] = o?.Probe?.ToRecord();
            episode["taskExit"] = o?.TaskExit;
            episode["reset"] = o?.Result;
            JsonLog.Append(Paths.UserLog, episode);

            var r = o?.Result;
            if (o == null || o.TaskExit != 0)
                Problem("Couldn't start the reset", "The Keyboard Rescue tasks are missing. Reinstall Keyboard Rescue.");
            else if (r == null)
                Problem("The reset didn't answer", "Press Fix again to try a stronger reset.");
            else if (r.TryGetValue("blockedBy", out var b) && b is string app && app.Length > 0)
                Problem(app + " blocked the reset", "Close " + app + " (it keeps the keyboard open), then press Fix again.");
            else if (!Flag(r, "found"))
                Problem("Keyboard not found", "No ASUS N-KEY keyboard was found on this PC.");
            else if (Flag(r, "needsReboot"))
                Problem("Restart needed", "Windows needs a restart to finish resetting the keyboard.");
            else if (!Flag(r, "success"))
                Problem("Reset level " + level + " had a problem", "Press Fix again for a stronger reset.");
            else
            {
                _awaitingSince = _lastResetAt;
                _awaitingLevel = level;
                _notify(TrayState.Ok, "Keyboard reset (level " + level + ")",
                    "Type something to check. Still dead? Press Fix again for a stronger reset.", ToolTipIcon.Info);
            }
        }

        private void OnNkeyKey()
        {
            if (_awaitingSince == null) return;
            var seconds = (DateTime.Now - _awaitingSince.Value).TotalSeconds;
            JsonLog.Append(Paths.UserLog, new Dictionary<string, object>
            {
                { "mode", "confirm" }, { "level", _awaitingLevel }, { "secondsAfterReset", Math.Round(seconds, 1) },
            });
            _awaitingSince = null;
            _notify(TrayState.Ok, "Keyboard is working", "Reset level " + _awaitingLevel + " fixed it.", ToolTipIcon.Info);
        }

        private void Problem(string title, string text)
        {
            SystemSounds.Exclamation.Play();
            _notify(TrayState.Problem, title, text, ToolTipIcon.Warning);
        }

        private Dictionary<string, object> Snapshot(string source, DateTime now) => new Dictionary<string, object>
        {
            { "mode", "episode" },
            { "source", source },
            { "nkeyKeyAgeSec", Age(_monitor.LastNkeyKey, now) },
            { "otherKeyAgeSec", Age(_monitor.LastOtherKey, now) },
            { "pointerAgeSec", Age(_monitor.LastPointer, now) },
            { "vendorReportsSinceNkeyKey", _monitor.VendorReportsSinceNkeyKey },
            { "rawInput", new Dictionary<string, object> { { "keyboard", _monitor.KeyboardRegistered }, { "vendor", _monitor.VendorRegistered } } },
        };

        private static double? Age(DateTime? t, DateTime now) => t.HasValue ? Math.Round((now - t.Value).TotalSeconds, 1) : (double?)null;

        private static bool Flag(IDictionary<string, object> r, string key) => r.TryGetValue(key, out var v) && v is bool b && b;

        /// <summary>Runs `KeyboardRescue.exe probe` in a child process so a hung HID request can't stall the tray.</summary>
        private static HidProbeResult RunProbe()
        {
            try
            {
                var psi = new ProcessStartInfo(Assembly.GetEntryAssembly().Location, "probe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(ProbeTimeoutMs))
                    {
                        try { p.Kill(); } catch (InvalidOperationException) { }
                        return new HidProbeResult { LampArray = "timeout" };
                    }
                    return HidProbeResult.Parse(output.Result) ?? new HidProbeResult { LampArray = "fail" };
                }
            }
            catch (Exception)
            {
                return new HidProbeResult { LampArray = "fail" };
            }
        }
    }
}
