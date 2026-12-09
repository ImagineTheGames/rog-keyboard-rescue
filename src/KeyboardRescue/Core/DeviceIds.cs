using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KeyboardRescue.Core
{
    /// <summary>Which devices count as "the N-KEY keyboard", and log-safe forms of their IDs.</summary>
    internal static class DeviceIds
    {
        public const string OverrideFileName = "devices.txt";

        public static readonly IReadOnlyList<string> Default = new[] { @"USB\VID_0B05&PID_19B6" };

        private static readonly Regex VidPid =
            new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ValidOverride =
            new Regex(@"^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Port =
            new Regex(@"Port_#(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Defaults plus valid lines from devices.txt in <paramref name="installDir"/>.
        /// Callers pass the admin-only install folder; nothing else is trusted.
        /// </summary>
        public static IReadOnlyList<string> Load(string installDir)
        {
            var result = new List<string>(Default);
            string file;
            try { file = Path.Combine(installDir, OverrideFileName); }
            catch (ArgumentException) { return result; }
            if (!File.Exists(file)) return result;

            IEnumerable<string> lines;
            try { lines = File.ReadAllLines(file); }
            catch (IOException) { return result; }
            catch (UnauthorizedAccessException) { return result; }

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                if (!ValidOverride.IsMatch(line)) continue;
                var normalized = line.ToUpperInvariant();
                if (!result.Any(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase)))
                    result.Add(normalized);
            }
            return result;
        }

        public static bool TryParseVidPid(string devicePath, out ushort vid, out ushort pid)
        {
            vid = 0;
            pid = 0;
            if (string.IsNullOrEmpty(devicePath)) return false;
            var m = VidPid.Match(devicePath);
            if (!m.Success) return false;
            vid = ushort.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            pid = ushort.Parse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>True if the device path (raw input, HID or PnP) has the VID/PID of any configured ID.</summary>
        public static bool IsNKey(string devicePath, IReadOnlyList<string> ids)
        {
            ushort vid, pid;
            if (!TryParseVidPid(devicePath, out vid, out pid)) return false;
            foreach (var id in ids)
            {
                ushort v, p;
                if (TryParseVidPid(id, out v, out p) && v == vid && p == pid) return true;
            }
            return false;
        }

        /// <summary>"USB\VID_0B05&amp;PID_19B6\5&amp;274D72C6&amp;0&amp;3" becomes "USB\VID_0B05&amp;PID_19B6": no instance-specific part in logs.</summary>
        public static string Sanitize(string instanceId)
        {
            if (instanceId == null) return null;
            var parts = instanceId.Split('\\');
            return parts.Length >= 2 ? parts[0] + "\\" + parts[1] : instanceId;
        }

        /// <summary>"Port_#0003.Hub_#0001" becomes 3.</summary>
        public static int? PortFromLocation(string locationInfo)
        {
            if (string.IsNullOrEmpty(locationInfo)) return null;
            var m = Port.Match(locationInfo);
            if (!m.Success) return null;
            return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }
    }
}
