using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeyboardRescue.Tray
{
    /// <summary>
    /// Windows 11 puts new tray icons in the hidden overflow. On first run, mark ours "always visible"
    /// (HKCU\Control Panel\NotifyIconSettings\*\IsPromoted) unless the user already chose either way.
    /// </summary>
    internal static class TrayPin
    {
        private const string SettingsKey = @"Control Panel\NotifyIconSettings";

        public static bool ShouldPromote(object isPromoted) => isPromoted == null;

        /// <summary>Windows stores the path either literally or as "{KnownFolderGuid}\rest".</summary>
        public static bool Matches(string registered, string exePath, Func<Guid, string> resolveKnownFolder)
        {
            if (string.IsNullOrEmpty(registered)) return false;
            var path = registered;
            if (path.StartsWith("{", StringComparison.Ordinal))
            {
                int end = path.IndexOf('}');
                Guid folder;
                if (end < 0 || !Guid.TryParse(path.Substring(0, end + 1), out folder)) return false;
                var root = resolveKnownFolder(folder);
                if (root == null) return false;
                path = root.TrimEnd('\\') + path.Substring(end + 1);
            }
            return string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Returns true if an entry for <paramref name="exePath"/> exists (promoted now or already decided).</summary>
        public static bool TryPromote(string exePath)
        {
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(SettingsKey))
                {
                    if (root == null) return false;
                    foreach (var name in root.GetSubKeyNames())
                    {
                        using (var entry = root.OpenSubKey(name, true))
                        {
                            if (entry == null || !Matches(entry.GetValue("ExecutablePath") as string, exePath, KnownFolder)) continue;
                            if (ShouldPromote(entry.GetValue("IsPromoted")))
                                entry.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                            return true;
                        }
                    }
                }
            }
            catch (Exception) { /* cosmetic only */ }
            return false;
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        private static string KnownFolder(Guid id)
        {
            IntPtr p;
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
    }
}
