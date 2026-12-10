using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using KeyboardRescue.Core;
using KeyboardRescue.Native;
using Microsoft.Win32;

namespace KeyboardRescue.Setup
{
    internal static class Installer
    {
        /// <summary>SYSTEM and Administrators: full control. Authenticated Users: read + run (not edit).</summary>
        public const string TaskSddl = "D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;AU)";

        private const int TASK_CREATE_OR_UPDATE = 6;
        private const int TASK_LOGON_SERVICE_ACCOUNT = 5;
        private const int ERROR_CANCELLED = 1223;
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private static readonly (string Name, string Args, bool Boot)[] Tasks =
        {
            ("Reset1", "reset 1", false),
            ("Reset2", "reset 2", false),
            ("Reset3", "reset 3", false),
            ("Ensure", "ensure", true),
        };

        private static string TranscriptPath => Path.Combine(Path.GetTempPath(), "KeyboardRescue-setup.log");
        private static string SelfPath => Assembly.GetEntryAssembly().Location;

        private const string ElevatedFlag = "--elevated";

        public static int Run(string verb, string[] args)
        {
            // The elevated copy only writes the transcript; the original process prints it once.
            bool relaunched = Array.IndexOf(args, ElevatedFlag) >= 0;
            if (!relaunched) ConsoleOut.Attach();
            if (!Program.IsAdmin()) return RelaunchElevated(verb);

            var log = new StringBuilder();
            int code;
            try
            {
                code = verb == "install" ? Install(log) : Uninstall(log);
            }
            catch (Exception e)
            {
                log.AppendLine("FAILED: " + e.GetType().Name + ": " + e.Message);
                code = Program.ExitFailed;
            }
            try { File.WriteAllText(TranscriptPath, log.ToString()); } catch (IOException) { }
            if (!relaunched) Console.Write(log.ToString());
            return code;
        }

        private static int RelaunchElevated(string verb)
        {
            Console.WriteLine("Keyboard Rescue " + verb + ": asking Windows for admin rights - click Yes on the prompt.");
            try { File.Delete(TranscriptPath); } catch (IOException) { }

            int code;
            try
            {
                var psi = new ProcessStartInfo(SelfPath, verb + " " + ElevatedFlag) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit();
                    code = p.ExitCode;
                }
            }
            catch (Win32Exception e) when (e.NativeErrorCode == ERROR_CANCELLED)
            {
                Console.WriteLine("Cancelled at the admin prompt. Nothing was changed.");
                return ERROR_CANCELLED;
            }

            if (File.Exists(TranscriptPath)) Console.Write(File.ReadAllText(TranscriptPath));
            return code;
        }

        private static int Install(StringBuilder log)
        {
            StopTray(log);

            Directory.CreateDirectory(Paths.InstallDir);
            if (!string.Equals(Path.GetFullPath(SelfPath), Path.GetFullPath(Paths.InstalledExe), StringComparison.OrdinalIgnoreCase))
                File.Copy(SelfPath, Paths.InstalledExe, true);
            log.AppendLine("Program:  " + Paths.InstalledExe);

            SecureLogFolder(log);
            log.AppendLine("Logs:     " + Paths.ProgramDataDir + " (system), " + Paths.UserLogDir + " (yours)");

            dynamic service = ConnectScheduler();
            dynamic folder = GetOrCreateFolder(service);
            foreach (var t in Tasks)
            {
                folder.RegisterTask(t.Name, TaskXml.Build(Paths.InstalledExe, t.Args, t.Boot),
                    TASK_CREATE_OR_UPDATE, "SYSTEM", null, TASK_LOGON_SERVICE_ACCOUNT, TaskSddl);
                log.AppendLine("Task:     " + Paths.TaskPath(t.Name));
            }

            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                key.SetValue(Paths.AppName, "\"" + Paths.InstalledExe + "\" tray");
            log.AppendLine("Startup:  tray icon starts when you sign in");

            folder.GetTask("Ensure").Run(null);

            // explorer.exe starts the tray un-elevated, as the signed-in user.
            Process.Start(new ProcessStartInfo(Paths.ExplorerExe, "\"" + Paths.InstalledExe + "\"")
                { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            log.AppendLine("Installed. The keyboard icon is in the tray by the clock (it may be under the ^ arrow).");
            return Program.ExitOk;
        }

        private static int Uninstall(StringBuilder log)
        {
            StopTray(log);

            dynamic service = ConnectScheduler();
            try
            {
                dynamic folder = service.GetFolder(Paths.TaskFolder);
                foreach (var t in Tasks)
                {
                    try { folder.DeleteTask(t.Name, 0); log.AppendLine("Removed task " + Paths.TaskPath(t.Name)); }
                    catch (Exception) { /* already gone */ }
                }
                service.GetFolder("\\").DeleteFolder(Paths.TaskFolder.TrimStart('\\'), 0);
            }
            catch (Exception) { /* folder already gone */ }

            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                key?.DeleteValue(Paths.AppName, false);
            log.AppendLine("Removed startup entry");

            if (Directory.Exists(Paths.InstallDir))
            {
                bool runningFromInstallDir = SelfPath.StartsWith(Paths.InstallDir + "\\", StringComparison.OrdinalIgnoreCase);
                if (runningFromInstallDir)
                {
                    // Can't delete our own running exe: let cmd remove the folder after we exit.
                    Process.Start(new ProcessStartInfo(Paths.CmdExe,
                        "/c \"\"" + Paths.PingExe + "\" 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + Paths.InstallDir + "\"\"")
                    { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
                }
                else
                {
                    Directory.Delete(Paths.InstallDir, true);
                }
                log.AppendLine("Removed " + Paths.InstallDir);
            }

            log.AppendLine("Uninstalled. Logs kept in " + Paths.ProgramDataDir + " and " + Paths.UserLogDir);
            return Program.ExitOk;
        }

        private static void StopTray(StringBuilder log)
        {
            EventWaitHandle exit;
            if (EventWaitHandle.TryOpenExisting(Signals.ExitEvent, out exit))
                using (exit) exit.Set();

            int pid;
            if (!File.Exists(Paths.TrayPidFile) || !int.TryParse(File.ReadAllText(Paths.TrayPidFile).Trim(), out pid)) return;
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    if (!string.Equals(p.ProcessName, Paths.AppName, StringComparison.OrdinalIgnoreCase)) return;
                    if (!p.WaitForExit(3000)) p.Kill();
                    log.AppendLine("Stopped running tray");
                }
            }
            catch (ArgumentException) { /* not running */ }
            catch (InvalidOperationException) { /* exited meanwhile */ }
        }

        /// <summary>
        /// Makes C:\ProgramData\KeyboardRescue a real folder owned by Administrators that only SYSTEM and
        /// Administrators can write. Anything a normal user may have pre-created there (a folder they own,
        /// a junction to somewhere else) is moved aside or unlinked first, never followed.
        /// </summary>
        private static void SecureLogFolder(StringBuilder log)
        {
            var dir = Paths.ProgramDataDir;
            if (Directory.Exists(dir) && LogFolderTrust.IsReparsePoint(dir))
            {
                Directory.Delete(dir, false); // removes the link itself, not its target
                log.AppendLine("Removed a link that was in place of the log folder");
            }
            else if (Directory.Exists(dir) && !LogFolderTrust.IsTrusted(dir))
            {
                var aside = dir + ".untrusted-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                Directory.Move(dir, aside);
                log.AppendLine("Moved an untrusted log folder aside: " + aside);
            }

            var sec = new DirectorySecurity();
            sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            sec.SetAccessRuleProtection(true, false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));

            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir, sec);
            Directory.SetAccessControl(dir, sec);

            if (!LogFolderTrust.IsTrusted(dir))
                throw new InvalidOperationException("The log folder " + dir + " could not be secured.");
        }

        private static dynamic ConnectScheduler()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service;
        }

        private static dynamic GetOrCreateFolder(dynamic service)
        {
            try { return service.GetFolder(Paths.TaskFolder); }
            catch (Exception) { return service.GetFolder("\\").CreateFolder(Paths.TaskFolder.TrimStart('\\'), TaskSddl); }
        }
    }
}
