using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using KeyboardRescue.Core;
using KeyboardRescue.Native;

namespace KeyboardRescue
{
    internal static class Program
    {
        public const int ExitOk = 0;
        public const int ExitNotFound = 2;
        public const int ExitFailed = 3;
        public const int ExitNeedsReboot = 4;
        public const int ExitNotAdmin = 5;
        public const int ExitUsage = 64;

        [STAThread]
        private static int Main(string[] args)
        {
            var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "tray";
            try
            {
                switch (mode)
                {
                    case "tray": return RunTray();
                    case "fix": return RunFix();
                    case "reset": return RunReset(args);
                    case "ensure": return RunEnsure();
                    case "diag": return RunDiag();
                    case "probe": return RunProbe();
                    case "install":
                    case "uninstall": return Setup.Installer.Run(mode, args);
                    default:
                        ConsoleOut.Attach();
                        Console.Error.WriteLine("usage: KeyboardRescue.exe [tray|fix|reset 1|2|3|ensure|probe|diag|install|uninstall]");
                        return ExitUsage;
                }
            }
            catch (Exception e)
            {
                var crash = new Dictionary<string, object>
                {
                    { "mode", mode }, { "crash", e.GetType().FullName + ": " + LogText.Scrub(e.Message) },
                };
                if (!IsAdmin()) JsonLog.Append(Paths.UserLog, crash);
                else if (LogFolderTrust.IsTrusted(Paths.ProgramDataDir)) JsonLog.Append(Paths.SystemLog, crash);
                return ExitFailed;
            }
        }

        private static int RunTray()
        {
            bool created;
            using (var mutex = new Mutex(true, Signals.TrayMutex, out created))
            {
                if (!created) return ExitOk; // already running
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Application.Run(new Tray.TrayApp());
            }
            return ExitOk;
        }

        /// <summary>What a mouse button launches: ask the tray to fix (with escalation), or run level 1 directly.</summary>
        private static int RunFix()
        {
            EventWaitHandle fix;
            if (EventWaitHandle.TryOpenExisting(Signals.FixEvent, out fix))
            {
                using (fix) fix.Set();
                return ExitOk;
            }
            string output;
            return new ProcessCommandRunner().Run(Paths.SchtasksExe, "/run /tn \"" + Paths.TaskPath("Reset1") + "\"", out output) == 0
                ? ExitOk : ExitFailed;
        }

        private static int RunReset(string[] args)
        {
            int level;
            if (args.Length < 2 || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out level)
                || level < 1 || level > EscalationPolicy.MaxLevel)
                return ExitUsage;
            if (!IsAdmin()) return ExitNotAdmin;

            var result = new ResetEngine(new WindowsPnp(), new ProcessCommandRunner(), null,
                    new WindowsPortCycler(), BlockerFinder.Find)
                .Reset(level, DeviceIds.Load(Paths.InstallDir));
            Log("reset", result);
            return ExitCodeFor(result);
        }

        private static int RunEnsure()
        {
            if (!IsAdmin()) return ExitNotAdmin;
            var result = new ResetEngine(new WindowsPnp(), new ProcessCommandRunner(), null, new WindowsPortCycler())
                .Ensure(DeviceIds.Load(Paths.InstallDir));
            Log("ensure", result);
            return ExitCodeFor(result);
        }

        private static int RunDiag()
        {
            ConsoleOut.Attach();
            var pnp = new WindowsPnp();
            var ids = DeviceIds.Load(Paths.InstallDir);
            Console.WriteLine("Keyboard Rescue diagnostics");
            Console.WriteLine("  hardware ids : " + string.Join(", ", ids));
            foreach (var port in WindowsPortCycler.FindPorts(ids))
                Console.WriteLine("  on USB hub port {0} ({1})", port.Port, port.HubPath.Split('#')[1]);
            var parent = pnp.FindParent(ids);
            if (parent == null)
            {
                Console.WriteLine("  N-KEY keyboard not found in Windows' device list");
                return ExitNotFound;
            }
            foreach (var n in pnp.Tree(parent))
            {
                var s = n.State;
                Console.WriteLine("{0}{1,-46} {2,-8} problem={3,-3} port={4} arrived={5}  {6}",
                    new string(' ', 2 + n.Depth * 2), DeviceIds.Sanitize(n.InstanceId),
                    !s.Present ? "MISSING" : s.Disabled ? "DISABLED" : s.StatusOk ? "OK" : "PROBLEM",
                    s.ProblemCode, s.Port?.ToString(CultureInfo.InvariantCulture) ?? "-",
                    s.LastArrival?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "-", n.Name);
            }
            return ExitOk;
        }

        private static int RunProbe()
        {
            ConsoleOut.Attach();
            Console.WriteLine(HidProbe.Run(DeviceIds.Load(Paths.InstallDir)).ToJson());
            return ExitOk;
        }

        private static void Log(string mode, ResetResult result)
        {
            // Never write as SYSTEM into a folder a normal user could have planted or redirected.
            if (!LogFolderTrust.IsTrusted(Paths.ProgramDataDir)) return;
            var record = result.ToRecord();
            record["mode"] = mode;
            JsonLog.Append(Paths.SystemLog, record);
        }

        private static int ExitCodeFor(ResetResult r) =>
            !r.Found ? ExitNotFound : r.NeedsReboot ? ExitNeedsReboot : r.Success ? ExitOk : ExitFailed;

        internal static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
