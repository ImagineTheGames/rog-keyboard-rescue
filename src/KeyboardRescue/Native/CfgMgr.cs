using System;
using System.Runtime.InteropServices;

namespace KeyboardRescue.Native
{
    /// <summary>Read-only Configuration Manager queries (cfgmgr32.dll).</summary>
    internal static class CfgMgr
    {
        public const int CR_SUCCESS = 0;
        public const int CR_BUFFER_SMALL = 0x1A;
        public const uint CM_LOCATE_DEVNODE_NORMAL = 0;
        public const uint CM_LOCATE_DEVNODE_PHANTOM = 1;
        public const uint CM_GETIDLIST_FILTER_ENUMERATOR = 0x1;
        public const uint DN_STARTED = 0x8;
        public const uint DN_HAS_PROBLEM = 0x400;
        public const int CM_PROB_DISABLED = 22;

        [StructLayout(LayoutKind.Sequential)]
        public struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
            public DEVPROPKEY(string guid, uint pid) { fmtid = new Guid(guid); this.pid = pid; }
        }

        public static readonly DEVPROPKEY DEVPKEY_Device_LocationInfo = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 15);
        public static readonly DEVPROPKEY DEVPKEY_Device_LastArrivalDate = new DEVPROPKEY("83da6326-97a6-4088-9453-a1923f573b29", 102);
        public static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        public static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 2);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_Device_ID_List_SizeW(out uint len, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint len, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type,
            [Out] byte[] buffer, ref uint size, uint flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Child(out uint child, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Sibling(out uint sibling, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_Device_IDW(uint devInst, [Out] char[] buffer, int len, uint flags);

        public static string[] DeviceIdList(string enumerator)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint len;
                if (CM_Get_Device_ID_List_SizeW(out len, enumerator, CM_GETIDLIST_FILTER_ENUMERATOR) != CR_SUCCESS) return new string[0];
                var buf = new char[len];
                int cr = CM_Get_Device_ID_ListW(enumerator, buf, len, CM_GETIDLIST_FILTER_ENUMERATOR);
                if (cr == CR_BUFFER_SMALL) continue; // device arrived between the two calls
                if (cr != CR_SUCCESS) return new string[0];
                return new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            }
            return new string[0];
        }

        public static string DeviceId(uint devInst)
        {
            var buf = new char[512];
            return CM_Get_Device_IDW(devInst, buf, buf.Length, 0) == CR_SUCCESS ? new string(buf).TrimEnd('\0') : null;
        }

        public static string StringProperty(uint devInst, DEVPROPKEY key)
        {
            var bytes = RawProperty(devInst, key);
            return bytes == null ? null : System.Text.Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        }

        public static uint? UInt32Property(uint devInst, DEVPROPKEY key)
        {
            var bytes = RawProperty(devInst, key);
            return bytes == null || bytes.Length < 4 ? (uint?)null : BitConverter.ToUInt32(bytes, 0);
        }

        public static DateTime? FileTimeProperty(uint devInst, DEVPROPKEY key)
        {
            var bytes = RawProperty(devInst, key);
            if (bytes == null || bytes.Length < 8) return null;
            return DateTime.FromFileTime(BitConverter.ToInt64(bytes, 0));
        }

        private static byte[] RawProperty(uint devInst, DEVPROPKEY key)
        {
            uint type, size = 0;
            int cr = CM_Get_DevNode_PropertyW(devInst, ref key, out type, null, ref size, 0);
            if (cr != CR_BUFFER_SMALL || size == 0) return null;
            var buf = new byte[size];
            return CM_Get_DevNode_PropertyW(devInst, ref key, out type, buf, ref size, 0) == CR_SUCCESS ? buf : null;
        }
    }
}
