using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace KeyboardRescue.Core
{
    /// <summary>Finds the SYSTEM task's answer to a reset request in reset.jsonl.</summary>
    internal static class SystemLogReader
    {
        /// <summary>Latest record of <paramref name="mode"/> (and <paramref name="level"/>, if given) stamped at or after <paramref name="since"/>, or null.</summary>
        public static IDictionary<string, object> FindResult(IEnumerable<string> lines, DateTimeOffset since, string mode, int? level = null)
        {
            var ser = new JavaScriptSerializer();
            foreach (var line in lines.Reverse())
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Dictionary<string, object> rec;
                try { rec = ser.Deserialize<Dictionary<string, object>>(line); }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                if (rec == null) continue;

                if (!rec.TryGetValue("mode", out var m) || !string.Equals(m as string, mode, StringComparison.Ordinal)) continue;
                if (!rec.TryGetValue("t", out var t) || !(t is string ts)) continue;
                if (!DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) continue;
                if (stamp < since) continue;
                if (level.HasValue && !(rec.TryGetValue("level", out var l) && l is int li && li == level.Value)) continue;
                return rec;
            }
            return null;
        }

        /// <summary>Reads the tail of the live log without blocking the writer.</summary>
        public static IEnumerable<string> ReadLines(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    var lines = new List<string>();
                    string line;
                    while ((line = reader.ReadLine()) != null) lines.Add(line);
                    return lines;
                }
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
    }
}
