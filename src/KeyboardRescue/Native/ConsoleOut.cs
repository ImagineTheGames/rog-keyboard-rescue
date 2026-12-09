using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KeyboardRescue.Native
{
    /// <summary>WinExe has no console; attach to the parent's so `diag`, `probe`, `install` can print.</summary>
    internal static class ConsoleOut
    {
        private const int ATTACH_PARENT_PROCESS = -1;
        private const int STD_OUTPUT_HANDLE = -11;

        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int handle);

        public static void Attach()
        {
            var h = GetStdHandle(STD_OUTPUT_HANDLE);
            if (h != IntPtr.Zero && h != new IntPtr(-1)) return; // already redirected (pipe/file): use as is
            if (AttachConsole(ATTACH_PARENT_PROCESS))
            {
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
                Console.WriteLine();
            }
        }
    }
}
