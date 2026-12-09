using System;
using System.Diagnostics;

namespace KeyboardRescue.Core
{
    internal sealed class ProcessCommandRunner : ICommandRunner
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

        public int Run(string exe, string args, out string output)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit((int)Timeout.TotalMilliseconds))
                {
                    try { p.Kill(); } catch (InvalidOperationException) { }
                    output = "timeout";
                    return -1;
                }
                output = stdout.Result + stderr.Result;
                return p.ExitCode;
            }
        }
    }
}
