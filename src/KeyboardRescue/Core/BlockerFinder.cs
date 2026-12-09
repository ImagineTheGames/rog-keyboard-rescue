using System;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;

namespace KeyboardRescue.Core
{
    /// <summary>Which app vetoed a device removal: Kernel-PnP event 225 names it.</summary>
    internal static class BlockerFinder
    {
        public static string Find(DateTime since, string instanceId)
        {
            var query = string.Format(CultureInfo.InvariantCulture,
                "*[System[Provider[@Name='Microsoft-Windows-Kernel-PnP'] and (EventID=225) and TimeCreated[@SystemTime>='{0}']]]",
                since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
            string found = null;
            using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query)))
            {
                for (var e = reader.ReadEvent(); e != null; e = reader.ReadEvent())
                {
                    using (e)
                    {
                        if (e.Properties.Count < 5) continue;
                        var device = e.Properties[4].Value as string;
                        var app = e.Properties[2].Value as string;
                        if (app != null && string.Equals(device, instanceId, StringComparison.OrdinalIgnoreCase))
                            found = Path.GetFileName(app); // file name only: the full path contains the user's folder
                    }
                }
            }
            return found;
        }
    }
}
