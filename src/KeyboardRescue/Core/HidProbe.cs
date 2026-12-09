using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using KeyboardRescue.Native;
using Microsoft.Win32.SafeHandles;

namespace KeyboardRescue.Core
{
    /// <summary>
    /// Read-only health check of the keyboard controller's HID collections. The only report ever
    /// requested is the standard LampArray attributes feature report (what Windows Dynamic Lighting reads).
    /// No vendor commands are sent.
    /// </summary>
    internal static class HidProbe
    {
        private const ushort LampArrayPage = 0x59;
        private const ushort LampCountUsage = 0x03;

        public static HidProbeResult Run(IReadOnlyList<string> ids)
        {
            var result = new HidProbeResult { LampArray = "absent" };
            foreach (var path in Hid.InterfacePaths())
            {
                if (!DeviceIds.IsNKey(path, ids)) continue;
                result.Collections.Add(ProbeOne(path, result));
            }
            return result;
        }

        private static CollectionProbe ProbeOne(string path, HidProbeResult result)
        {
            var c = new CollectionProbe { Open = "rw", Feature = "n/a" };
            var h = Hid.CreateFile(path, Hid.GENERIC_READ | Hid.GENERIC_WRITE, Hid.FILE_SHARE_READ_WRITE, IntPtr.Zero, Hid.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid)
            {
                c.Err = Marshal.GetLastWin32Error();
                c.Open = "zero";
                h = Hid.CreateFile(path, 0, Hid.FILE_SHARE_READ_WRITE, IntPtr.Zero, Hid.OPEN_EXISTING, 0, IntPtr.Zero);
                if (h.IsInvalid)
                {
                    c.Open = "fail";
                    c.Err = Marshal.GetLastWin32Error();
                    return c;
                }
            }

            using (h)
            {
                var attrs = new Hid.HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(Hid.HIDD_ATTRIBUTES)) };
                c.Attrs = Hid.HidD_GetAttributes(h, ref attrs);

                IntPtr preparsed;
                if (!Hid.HidD_GetPreparsedData(h, out preparsed)) return c;
                try
                {
                    var caps = new byte[Hid.CapsSize];
                    if (Hid.HidP_GetCaps(preparsed, caps) != Hid.HIDP_STATUS_SUCCESS) return c;
                    ushort usage = BitConverter.ToUInt16(caps, 0);
                    ushort page = BitConverter.ToUInt16(caps, 2);
                    ushort featureLen = BitConverter.ToUInt16(caps, 8);
                    ushort featureValueCaps = BitConverter.ToUInt16(caps, 60);
                    c.Up = page.ToString("X4", CultureInfo.InvariantCulture);
                    c.U = usage.ToString("X4", CultureInfo.InvariantCulture);

                    if (page == LampArrayPage && c.Open == "rw")
                    {
                        c.Feature = ReadLampArrayAttributes(h, preparsed, featureLen, featureValueCaps) ? "ok" : "fail";
                        result.LampArray = c.Feature;
                    }
                }
                finally { Hid.HidD_FreePreparsedData(preparsed); }
            }
            return c;
        }

        private static bool ReadLampArrayAttributes(SafeFileHandle h, IntPtr preparsed, ushort featureLen, ushort count)
        {
            if (count == 0 || featureLen == 0) return false;
            var buf = new byte[Hid.ValueCapsSize * count];
            ushort n = count;
            if (Hid.HidP_GetValueCaps(Hid.HidP_Feature, buf, ref n, preparsed) != Hid.HIDP_STATUS_SUCCESS) return false;

            for (int i = 0; i < n; i++)
            {
                int o = i * Hid.ValueCapsSize;
                ushort page = BitConverter.ToUInt16(buf, o);
                byte reportId = buf[o + 2];
                bool isRange = buf[o + 12] != 0;
                ushort usageMin = BitConverter.ToUInt16(buf, o + 56);
                ushort usageMax = isRange ? BitConverter.ToUInt16(buf, o + 58) : usageMin;
                if (page != LampArrayPage || LampCountUsage < usageMin || LampCountUsage > usageMax) continue;

                var report = new byte[featureLen];
                report[0] = reportId;
                return Hid.HidD_GetFeature(h, report, report.Length);
            }
            return false;
        }
    }
}
