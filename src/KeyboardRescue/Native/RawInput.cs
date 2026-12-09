using System;
using System.Runtime.InteropServices;
using System.Text;

namespace KeyboardRescue.Native
{
    internal static class RawInput
    {
        public const int WM_INPUT = 0x00FF;
        public const int WM_INPUT_DEVICE_CHANGE = 0x00FE;
        public const uint RIDEV_PAGEONLY = 0x20;
        public const uint RIDEV_INPUTSINK = 0x100;
        public const uint RIDEV_DEVNOTIFY = 0x2000;
        public const uint RID_HEADER = 0x10000005;
        public const uint RIDI_DEVICENAME = 0x20000007;
        public const uint RIM_TYPEMOUSE = 0;
        public const uint RIM_TYPEKEYBOARD = 1;
        public const uint RIM_TYPEHID = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort UsagePage;
            public ushort Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER
        {
            public uint Type;
            public uint Size;
            public IntPtr Device;
            public IntPtr WParam;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

        /// <summary>Used with RID_HEADER only: which device and what type, never the key or button data.</summary>
        [DllImport("user32.dll")]
        public static extern uint GetRawInputData(IntPtr rawInput, uint command, out RAWINPUTHEADER header, ref uint size, uint headerSize);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, StringBuilder data, ref uint size);

        public static bool Register(IntPtr target, ushort page, ushort usage, uint flags)
        {
            var d = new[] { new RAWINPUTDEVICE { UsagePage = page, Usage = usage, Flags = flags, Target = target } };
            return RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        public static string DeviceName(IntPtr device)
        {
            uint size = 0;
            GetRawInputDeviceInfo(device, RIDI_DEVICENAME, null, ref size);
            if (size == 0) return null;
            var sb = new StringBuilder((int)size + 1);
            return GetRawInputDeviceInfo(device, RIDI_DEVICENAME, sb, ref size) == uint.MaxValue ? null : sb.ToString();
        }
    }
}
