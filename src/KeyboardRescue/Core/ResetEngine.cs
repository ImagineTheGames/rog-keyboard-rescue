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
            { "steps", Steps.ToArray() },
            { "before", Before?.ToRecord() },
            { "after", After?.ToRecord() },
            { "elapsedMs", ElapsedMs },
        };
    }

    /// <summary>
    /// Resets the keyboard's USB composite device with pnputil.
    /// Level 1 restart, level 2 disable+enable, level 3 remove+rescan.
    /// </summary>
    internal sealed class ResetEngine
    {
        public const int RebootRequired = 3010;
        private const int EnableAttempts = 3;
        private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(10);

        private readonly IPnp _pnp;
        private readonly ICommandRunner _runner;
        private readonly Func<Func<bool>, TimeSpan, bool> _wait;
        private readonly TimeSpan _retryDelay;
        private readonly string _pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");

        public ResetEngine(IPnp pnp, ICommandRunner runner, Func<Func<bool>, TimeSpan, bool> wait = null)
        {
            _pnp = pnp;
            _runner = runner;
            _wait = wait ?? PollingWait;
            _retryDelay = wait == null ? TimeSpan.FromMilliseconds(500) : TimeSpan.Zero;
        }

        public ResetResult Reset(int level, IReadOnlyList<string> ids)
        {
            if (level < 1 || level > EscalationPolicy.MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            var sw = Stopwatch.StartNew();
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
                    stepsOk = Exec(r, "restart-device", "/restart-device \"" + id + "\"");
                    break;
                case 2:
                    bool disabled = false;
                    try
                    {
                        disabled = Exec(r, "disable-device", "/disable-device \"" + id + "\"");
                    }
                    finally
                    {
                        // Never leave the keyboard disabled, whatever happened above.
                        stepsOk = EnableWithRetry(r, id) && disabled;
                    }
                    break;
                default:
                    stepsOk = Exec(r, "remove-device", "/remove-device \"" + id + "\"");
                    stepsOk &= Exec(r, "scan-devices", "/scan-devices");
                    break;
            }

            Finish(r, id, stepsOk, sw);
            return r;
        }

        /// <summary>Idempotent repair: re-enable if disabled, rescan if missing. Runs at boot and tray start.</summary>
        public ResetResult Ensure(IReadOnlyList<string> ids)
        {
            var sw = Stopwatch.StartNew();
            var r = new ResetResult { Level = 0 };

            var id = _pnp.FindParent(ids);
            DeviceState state = id == null ? null : _pnp.GetState(id);
            bool stepsOk = true;

            if (id == null || !state.Present)
            {
                // After an interrupted remove-device the devnode is gone entirely: a rescan brings it back.
                stepsOk = Exec(r, "scan-devices", "/scan-devices");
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
