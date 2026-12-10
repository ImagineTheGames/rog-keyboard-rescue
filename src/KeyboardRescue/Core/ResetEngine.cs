using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace KeyboardRescue.Core
{
    internal sealed class ResetResult
    {
        public int Level { get; set; }
        public bool Found { get; set; }
        public bool Success { get; set; }
        public bool NeedsReboot { get; set; }
        public bool ReEnumerated { get; set; }
        /// <summary>File name of the app that vetoed the reset (Kernel-PnP event 225), if any.</summary>
        public string BlockedBy { get; set; }
        public List<string> Steps { get; } = new List<string>();
        public DeviceState Before { get; set; }
        public DeviceState After { get; set; }
        public long ElapsedMs { get; set; }

        public IDictionary<string, object> ToRecord() => new Dictionary<string, object>
        {
            { "level", Level },
            { "found", Found },
            { "success", Success },
            { "needsReboot", NeedsReboot },
            { "reEnumerated", ReEnumerated },
            { "blockedBy", BlockedBy },
            { "steps", Steps.ToArray() },
            { "before", Before?.ToRecord() },
            { "after", After?.ToRecord() },
            { "elapsedMs", ElapsedMs },
        };
    }

    /// <summary>
    /// Resets the keyboard's USB composite device.
    /// Level 1: USB port cycle (can't be vetoed by apps holding the device open), falling back to restart-device.
    /// Level 2: restart-device. Level 3: find the keyboard's hub port by VID/PID, cycle it, rescan.
    /// </summary>
    internal sealed class ResetEngine
    {
        public const int RebootRequired = 3010;
        private const int EnableAttempts = 3;
        private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan ReconnectTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan RecheckTimeout = TimeSpan.FromSeconds(3);

        private readonly IPnp _pnp;
        private readonly ICommandRunner _runner;
        private readonly Func<Func<bool>, TimeSpan, bool> _wait;
        private readonly TimeSpan _retryDelay;
        private readonly IPortCycler _cycler;
        private readonly Func<DateTime, string, string> _findBlocker;
        private readonly string _pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");

        public ResetEngine(IPnp pnp, ICommandRunner runner, Func<Func<bool>, TimeSpan, bool> wait = null,
            IPortCycler cycler = null, Func<DateTime, string, string> findBlocker = null)
        {
            _cycler = cycler;
            _findBlocker = findBlocker;
            _pnp = pnp;
            _runner = runner;
            _wait = wait ?? PollingWait;
            _retryDelay = wait == null ? TimeSpan.FromMilliseconds(500) : TimeSpan.Zero;
        }

        public ResetResult Reset(int level, IReadOnlyList<string> ids)
        {
            if (level < 1 || level > EscalationPolicy.MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            var sw = Stopwatch.StartNew();
            var started = DateTime.Now;
            var r = new ResetResult { Level = level };

            var id = _pnp.FindParent(ids);
            if (id == null)
            {
                r.ElapsedMs = sw.ElapsedMilliseconds;
                return r;
            }
            r.Found = true;
            r.Before = _pnp.GetState(id);

            bool stepsOk;
            switch (level)
            {
                case 1:
                    // A port cycle is a surprise removal: apps holding the device open cannot veto it.
                    stepsOk = CyclePort(r, id) || Exec(r, "restart-device", "/restart-device \"" + id + "\"");
                    break;
                case 2:
                    stepsOk = Exec(r, "restart-device", "/restart-device \"" + id + "\"");
                    break;
                default:
                    // Find the keyboard's hub port by asking the hubs (independent of Windows' device records),
                    // replug it, then rescan in case it came back as a new device.
                    stepsOk = CycleByIds(r, ids, id);
                    stepsOk &= Exec(r, "scan-devices", "/scan-devices");
                    break;
            }
            // No level uses remove-device: when an app vetoes it, the device is left half-removed.

            // A queued disable (from anywhere) takes effect when the device re-arrives: never leave it disabled.
            var afterAction = _pnp.GetState(id);
            if (afterAction.Present && afterAction.Disabled)
                stepsOk &= EnableWithRetry(r, id);

            if (!stepsOk && _findBlocker != null)
            {
                try { r.BlockedBy = _findBlocker(started.AddSeconds(-1), id); }
                catch (Exception) { /* diagnostics only */ }
            }

            Finish(r, id, stepsOk, sw);
            return r;
        }

        private bool CyclePort(ResetResult r, string id)
        {
            if (_cycler == null) return false;
            string detail;
            bool ok;
            try { ok = _cycler.Cycle(id, out detail); }
            catch (Exception e) { ok = false; detail = e.GetType().Name; }
            if (!ok)
            {
                r.Steps.Add("cycle-port failed " + detail);
                return false;
            }

            // The hub can accept the request and still not cycle a healthy port: only a reconnect counts.
            var before = r.Before?.LastArrival;
            bool reconnected = _wait(() =>
            {
                var s = _pnp.GetState(id);
                return s.Present && s.LastArrival != null && s.LastArrival != before;
            }, ReconnectTimeout);
            r.Steps.Add(reconnected ? "cycle-port ok" : "cycle-port ignored " + detail);
            return reconnected;
        }

        /// <summary>Cycles whichever hub port has the keyboard. With <paramref name="verifyId"/>, only a reconnect counts.</summary>
        private bool CycleByIds(ResetResult r, IReadOnlyList<string> ids, string verifyId)
        {
            if (_cycler == null) return false;
            string detail;
            bool cycled;
            try { cycled = _cycler.CycleByIds(ids, out detail); }
            catch (Exception e) { cycled = false; detail = e.GetType().Name; }
            if (!cycled)
            {
                r.Steps.Add("cycle-port-by-id none " + detail);
                return false;
            }
            if (verifyId == null)
            {
                r.Steps.Add("cycle-port-by-id ok " + detail);
                return true;
            }
            var before = r.Before?.LastArrival;
            bool reconnected = _wait(() =>
            {
                var s = _pnp.GetState(verifyId);
                return s.Present && s.LastArrival != null && s.LastArrival != before;
            }, ReconnectTimeout);
            r.Steps.Add((reconnected ? "cycle-port-by-id ok " : "cycle-port-by-id ignored ") + detail);
            return reconnected;
        }

        /// <summary>Idempotent repair: re-enable if disabled, rescan if missing. Runs at boot and tray start.</summary>
        public ResetResult Ensure(IReadOnlyList<string> ids)
        {
            var sw = Stopwatch.StartNew();
            var r = new ResetResult { Level = 0 };

            var id = _pnp.FindParent(ids);
            if (id == null)
            {
                // Device lists can be briefly incomplete (boot, another reset in flight): look again
                // before doing anything the user didn't ask for.
                _wait(() => (id = _pnp.FindParent(ids)) != null, RecheckTimeout);
            }
            DeviceState state = id == null ? null : _pnp.GetState(id);
            bool stepsOk = true;

            if (id == null || !state.Present)
            {
                // A half-removed keyboard (vetoed uninstall) only comes back through a real reconnect;
                // a removed one (uninstalled in Device Manager) comes back with a rescan.
                CycleByIds(r, ids, null);
                stepsOk = Exec(r, "scan-devices", "/scan-devices");
                _wait(() => _pnp.FindParent(ids) != null, StatusTimeout);
                id = _pnp.FindParent(ids);
                if (id == null)
                {
                    r.ElapsedMs = sw.ElapsedMilliseconds;
                    return r;
                }
            }
            else if (state.Disabled)
            {
                stepsOk = EnableWithRetry(r, id);
            }

            r.Found = true;
            r.Before = state ?? DeviceState.Missing(id);
            Finish(r, id, stepsOk, sw);
            return r;
        }

        private void Finish(ResetResult r, string id, bool stepsOk, Stopwatch sw)
        {
            DeviceState after = null;
            bool ok = _wait(() => (after = _pnp.GetState(id)).Present && after.StatusOk, StatusTimeout);
            if (!ok && after != null && after.Present && after.Disabled)
            {
                // A queued disable can take effect after the action returned: switch it back on.
                stepsOk &= EnableWithRetry(r, id);
                ok = _wait(() => (after = _pnp.GetState(id)).Present && after.StatusOk, StatusTimeout);
            }
            r.After = after ?? _pnp.GetState(id);
            r.ReEnumerated = r.Before?.LastArrival != null && r.After.LastArrival != null
                             && r.After.LastArrival != r.Before.LastArrival;
            r.Success = stepsOk && ok && !r.NeedsReboot;
            r.ElapsedMs = sw.ElapsedMilliseconds;
        }

        private bool EnableWithRetry(ResetResult r, string id)
        {
            for (int i = 0; i < EnableAttempts; i++)
            {
                if (Exec(r, "enable-device", "/enable-device \"" + id + "\"")) return true;
                if (_retryDelay > TimeSpan.Zero) Thread.Sleep(_retryDelay);
            }
            return false;
        }

        private bool Exec(ResetResult r, string verb, string args)
        {
            int code;
            try
            {
                string output;
                code = _runner.Run(_pnputil, args, out output);
            }
            catch (Exception e)
            {
                r.Steps.Add(verb + " error=" + e.GetType().Name);
                return false;
            }
            r.Steps.Add(verb + " exit=" + code);
            if (code == RebootRequired)
            {
                r.NeedsReboot = true;
                return false;
            }
            return code == 0;
        }

        private static bool PollingWait(Func<bool> condition, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                if (condition()) return true;
                if (sw.Elapsed >= timeout) return false;
                Thread.Sleep(250);
            }
        }
    }
}
