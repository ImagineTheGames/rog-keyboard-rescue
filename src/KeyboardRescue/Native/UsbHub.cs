using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using KeyboardRescue.Core;
using Microsoft.Win32.SafeHandles;

namespace KeyboardRescue.Native
{
    /// <summary>
    /// IOCTL_USB_HUB_CYCLE_PORT on the device's parent hub: the hub drops and re-enumerates the port,
    /// like unplugging and replugging. Windows treats it as a surprise removal, so apps holding the
    /// device open cannot veto it. Needs admin.
    /// </summary>
    internal sealed class WindowsPortCycler : IPortCycler
    {
        private const uint IOCTL_USB_HUB_CYCLE_PORT = 0x220444; // CTL_CODE(FILE_DEVICE_USB, 273, METHOD_BUFFERED, FILE_ANY_ACCESS)
        private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX = 0x220448; // function 274
        private const int MaxPorts = 64;
        private static readonly Guid GUID_DEVINTERFACE_USB_HUB = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        private static readonly CfgMgr.DEVPROPKEY DEVPKEY_Device_Address = new CfgMgr.DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 30);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_SizeW(out uint len, ref Guid guid, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string deviceId, [Out] char[] buffer, uint len, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuf, int inSize,
            byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

        public bool Cycle(string instanceId, out string detail)
        {
            uint devInst, hub;
            if (CfgMgr.CM_Locate_DevNodeW(out devInst, instanceId, CfgMgr.CM_LOCATE_DEVNODE_NORMAL) != CfgMgr.CR_SUCCESS)
            {
                detail = "device not present";
                return false;
            }
            if (CM_Get_Parent(out hub, devInst, 0) != CfgMgr.CR_SUCCESS)
            {
                detail = "no parent hub";
                return false;
            }

            uint port = CfgMgr.UInt32Property(devInst, DEVPKEY_Device_Address)
                        ?? (uint)(DeviceIds.PortFromLocation(CfgMgr.StringProperty(devInst, CfgMgr.DEVPKEY_Device_LocationInfo)) ?? 0);
            if (port == 0)
            {
                detail = "unknown port";
                return false;
            }

            var hubPath = InterfacePath(CfgMgr.DeviceId(hub));
            if (hubPath == null)
            {
                detail = "hub interface not found";
                return false;
            }

            return CyclePort(hubPath, port, out detail);
        }

        public bool CycleByIds(IReadOnlyList<string> ids, out string detail)
        {
            foreach (var match in FindPorts(ids))
                return CyclePort(match.HubPath, match.Port, out detail);
            detail = "no hub port has the keyboard";
            return false;
        }

        /// <summary>Hub ports whose connected device has one of the VID/PIDs: asked of the hubs, not of PnP.</summary>
        public static List<(string HubPath, uint Port)> FindPorts(IReadOnlyList<string> ids)
        {
            var found = new List<(string, uint)>();
            foreach (var hubPath in InterfacePaths(null))
            {
                using (var h = Hid.CreateFile(hubPath, Hid.GENERIC_WRITE, Hid.FILE_SHARE_READ_WRITE, IntPtr.Zero, Hid.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue;
                    for (uint port = 1; port <= MaxPorts; port++)
                    {
                        // USB_NODE_CONNECTION_INFORMATION_EX (packed): ConnectionIndex @0, device descriptor @4
                        // (idVendor @12, idProduct @14), ConnectionStatus @31 (1 = DeviceConnected).
                        var buf = new byte[512];
                        BitConverter.GetBytes(port).CopyTo(buf, 0);
                        int returned;
                        if (!DeviceIoControl(h, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, buf, buf.Length, buf, buf.Length, out returned, IntPtr.Zero))
                            break; // past the hub's last port
                        if (returned < 35 || BitConverter.ToUInt32(buf, 31) != 1) continue;
                        ushort vid = BitConverter.ToUInt16(buf, 12), pid = BitConverter.ToUInt16(buf, 14);
                        foreach (var id in ids)
                        {
                            ushort v, p;
                            if (DeviceIds.TryParseVidPid(id, out v, out p) && v == vid && p == pid)
                                found.Add((hubPath, port));
                        }
                    }
                }
            }
            return found;
        }

        private static bool CyclePort(string hubPath, uint port, out string detail)
        {
            using (var h = Hid.CreateFile(hubPath, Hid.GENERIC_WRITE, Hid.FILE_SHARE_READ_WRITE, IntPtr.Zero, Hid.OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    detail = "open hub error " + Marshal.GetLastWin32Error();
                    return false;
                }
                var buf = new byte[8]; // USB_CYCLE_PORT_PARAMS { ULONG ConnectionIndex; ULONG StatusReturned; }
                BitConverter.GetBytes(port).CopyTo(buf, 0);
                int returned;
                if (!DeviceIoControl(h, IOCTL_USB_HUB_CYCLE_PORT, buf, buf.Length, buf, buf.Length, out returned, IntPtr.Zero))
                {
                    detail = "port " + port + " ioctl error " + Marshal.GetLastWin32Error();
                    return false;
                }
                detail = "port " + port + " status " + BitConverter.ToUInt32(buf, 4);
                return true;
            }
        }

        private static string InterfacePath(string hubInstanceId)
        {
            var paths = InterfacePaths(hubInstanceId);
            return paths.Count > 0 ? paths[0] : null;
        }

        /// <summary>Present USB hub interface paths; all hubs when <paramref name="hubInstanceId"/> is null.</summary>
        private static List<string> InterfacePaths(string hubInstanceId)
        {
            var guid = GUID_DEVINTERFACE_USB_HUB;
            uint len;
            if (CM_Get_Device_Interface_List_SizeW(out len, ref guid, hubInstanceId, 0) != CfgMgr.CR_SUCCESS || len <= 1)
                return new List<string>();
            var buf = new char[len];
            if (CM_Get_Device_Interface_ListW(ref guid, hubInstanceId, buf, len, 0) != CfgMgr.CR_SUCCESS)
                return new List<string>();
            return new List<string>(new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
