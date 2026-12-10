using System;
using System.IO;

namespace KeyboardRescue.Core
{
    internal static class Paths
    {
        public const string AppName = "KeyboardRescue";
        public const string ExeName = "KeyboardRescue.exe";
        public const string TaskFolder = "\\KeyboardRescue";

        public static string InstallDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);

        public static string InstalledExe => Path.Combine(InstallDir, ExeName);

        public static string ProgramDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppName);

        public static string SystemLog => Path.Combine(ProgramDataDir, "reset.jsonl");

        public static string UserLogDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

        public static string UserLog => Path.Combine(UserLogDir, "episodes.jsonl");

        /// <summary>PID of the running tray, so the installer can stop it without touching other instances.</summary>
        public static string TrayPidFile => Path.Combine(UserLogDir, "tray.pid");

        public static string TaskPath(string name) => TaskFolder + "\\" + name;

        public static string SchtasksExe => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

        // Always launch system tools by full path: an elevated process must never pick up an
        // explorer.exe/cmd.exe/ping.exe planted next to the installer or in the current folder.
        public static string ExplorerExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        public static string CmdExe => Path.Combine(Environment.SystemDirectory, "cmd.exe");
        public static string PingExe => Path.Combine(Environment.SystemDirectory, "PING.EXE");
    }
}
