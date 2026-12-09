using System;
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
            var guid = GUID_DEVINTERFACE_USB_HUB;
            uint len;
            if (CM_Get_Device_Interface_List_SizeW(out len, ref guid, hubInstanceId, 0) != CfgMgr.CR_SUCCESS || len <= 1) return null;
            var buf = new char[len];
            if (CM_Get_Device_Interface_ListW(ref guid, hubInstanceId, buf, len, 0) != CfgMgr.CR_SUCCESS) return null;
            var paths = new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            return paths.Length > 0 ? paths[0] : null;
        }
    }
}
